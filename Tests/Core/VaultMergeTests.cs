using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vault.Tests.Core;

public sealed class VaultMergeTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Entries_added_on_each_device_are_all_kept()
    {
        var (pc, phone) = await NewDevicesAsync();
        await pc.Vault.AddAsync(NewEntry("From the PC"), Token);
        await phone.Vault.AddAsync(NewEntry("From the phone"), Token);

        await SynchronizeAsync(pc, phone);

        Assert.Equal(["From the PC", "From the phone"], Labels(pc));
        Assert.Equal(["From the PC", "From the phone"], Labels(phone));
    }

    [Fact]
    public async Task A_change_made_on_one_device_replaces_the_old_version_without_a_conflict()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await phone.Vault.UpdateAsync(entry with { Password = "second" }, cancellationToken: Token);
        await phone.Vault.UpdateAsync(entry with { Password = "third" }, cancellationToken: Token);

        await SynchronizeAsync(pc, phone);

        foreach (var device in new[] { pc, phone })
        {
            var merged = device.Vault.Find(entry.Id)!;
            Assert.Equal("third", merged.Password);
            Assert.Empty(merged.OtherVersions);
        }
    }

    [Fact]
    public async Task An_entry_changed_on_both_devices_keeps_the_latest_version_and_the_other_one()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await pc.Vault.UpdateAsync(entry with { Password = "from the PC" }, cancellationToken: Token);
        await WaitForNextDateAsync();
        await phone.Vault.UpdateAsync(entry with { Password = "from the phone" }, cancellationToken: Token);

        await SynchronizeAsync(pc, phone);

        foreach (var device in new[] { pc, phone })
        {
            var merged = device.Vault.Find(entry.Id)!;
            Assert.Equal("from the phone", merged.Password);
            Assert.Equal("from the PC", Assert.Single(merged.OtherVersions).Password);
        }

        // The form only gives the fields of the entry: the other version must not be lost
        await pc.Vault.UpdateAsync(entry with { Password = "chosen" }, cancellationToken: Token);
        Assert.Equal(["chosen", "from the PC"], pc.Vault.Find(entry.Id)!.GetPasswords());
        await SynchronizeAsync(pc, phone);
        Assert.Equal(["chosen", "from the PC"], phone.Vault.Find(entry.Id)!.GetPasswords());
    }

    [Theory]
    [InlineData("from the PC")]
    [InlineData("from the phone")]
    public async Task The_version_chosen_on_a_device_replaces_the_other_one_everywhere(string choice)
    {
        var (pc, phone, id) = await NewDevicesWithTwoVersionsAsync();

        await KeepAsync(pc, id, choice);
        await SynchronizeAsync(pc, phone);

        foreach (var device in new[] { pc, phone })
        {
            Assert.Equal([choice], device.Vault.Find(id)!.GetPasswords());
        }
    }

    [Fact]
    public async Task Different_choices_made_on_both_devices_are_both_kept()
    {
        var (pc, phone, id) = await NewDevicesWithTwoVersionsAsync();

        await KeepAsync(pc, id, "from the PC");
        await KeepAsync(phone, id, "from the phone");
        await SynchronizeAsync(pc, phone);

        foreach (var device in new[] { pc, phone })
        {
            Assert.Equal(["from the PC", "from the phone"], device.Vault.Find(id)!.GetPasswords().Order());
        }
    }

    [Fact]
    public async Task A_version_received_after_the_display_is_not_replaced_by_the_choice()
    {
        var (pc, phone, id) = await NewDevicesWithTwoVersionsAsync();
        var shown = pc.Vault.Find(id)!;
        await phone.Vault.UpdateAsync(phone.Vault.Find(id)! with { Password = "received" }, cancellationToken: Token);
        await MergeAsync(pc, phone);

        await pc.Vault.KeepVersionAsync(shown, shown.GetVersions().First(version => version.Password == "from the PC"), Token);

        Assert.Equal(["from the PC", "received"], pc.Vault.Find(id)!.GetPasswords());
    }

    [Fact]
    public async Task A_choice_that_cannot_be_applied_changes_nothing()
    {
        var (pc, _, id) = await NewDevicesWithTwoVersionsAsync();
        var shown = pc.Vault.Find(id)!;
        var unknown = shown.GetVersions().First() with { Password = "unknown" };

        await Assert.ThrowsAsync<ArgumentException>(() => pc.Vault.KeepVersionAsync(shown, unknown, Token));
        Assert.Equal(shown, pc.Vault.Find(id));

        await pc.Vault.DeleteAsync(id, Token);
        var error = await Assert.ThrowsAsync<VaultException>(() => pc.Vault.KeepVersionAsync(shown, shown.GetVersions().First(), Token));
        Assert.Equal(VaultErrorCode.EntryNotFound, error.Code);
    }

    [Fact]
    public async Task The_same_change_made_on_both_devices_is_not_a_conflict()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await pc.Vault.UpdateAsync(entry with { Password = "same" }, cancellationToken: Token);
        var tablet = await NewDeviceAsync(await pc.Storage.LoadAsync(Token));
        await WaitForNextDateAsync();
        await phone.Vault.UpdateAsync(entry with { Password = "same" }, cancellationToken: Token);

        await SynchronizeAsync(pc, phone);

        Assert.Equal("same", pc.Vault.Find(entry.Id)!.Password);
        Assert.Empty(pc.Vault.Find(entry.Id)!.OtherVersions);

        // Both versions are replaced by the next change, for a third device too
        await phone.Vault.UpdateAsync(entry with { Password = "next" }, cancellationToken: Token);
        await SynchronizeAsync(phone, tablet);
        Assert.Equal(["next"], tablet.Vault.Find(entry.Id)!.GetPasswords());
    }

    [Fact]
    public async Task A_deletion_is_applied_on_the_other_device()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await phone.Vault.DeleteAsync(entry.Id, Token);

        await SynchronizeAsync(pc, phone);

        Assert.Null(pc.Vault.Find(entry.Id));
        Assert.Null(phone.Vault.Find(entry.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_entry_deleted_on_a_device_and_changed_on_the_other_is_kept(bool changedFirst)
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        if (changedFirst)
        {
            await pc.Vault.UpdateAsync(entry with { Password = "changed" }, cancellationToken: Token);
            await WaitForNextDateAsync();
        }

        await phone.Vault.DeleteAsync(entry.Id, Token);
        if (!changedFirst)
        {
            await WaitForNextDateAsync();
            await pc.Vault.UpdateAsync(entry with { Password = "changed" }, cancellationToken: Token);
        }

        await SynchronizeAsync(pc, phone);

        Assert.Equal("changed", pc.Vault.Find(entry.Id)!.Password);
        Assert.Equal("changed", phone.Vault.Find(entry.Id)!.Password);

        // The deletion can be done again
        await phone.Vault.DeleteAsync(entry.Id, Token);
        await SynchronizeAsync(pc, phone);
        Assert.Null(pc.Vault.Find(entry.Id));
    }

    [Fact]
    public async Task A_deleted_version_does_not_come_back_with_an_entry_kept_by_another_change()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await phone.Vault.UpdateAsync(entry with { Password = "deleted" }, cancellationToken: Token);
        var tablet = await NewDeviceAsync(await phone.Storage.LoadAsync(Token));
        await phone.Vault.DeleteAsync(entry.Id, Token);
        await pc.Vault.UpdateAsync(entry with { Password = "kept" }, cancellationToken: Token);

        await SynchronizeAsync(pc, phone);
        await SynchronizeAsync(pc, tablet);

        Assert.Equal(["kept"], pc.Vault.Find(entry.Id)!.GetPasswords());
        Assert.Equal(["kept"], tablet.Vault.Find(entry.Id)!.GetPasswords());
    }

    [Fact]
    public async Task The_trace_of_a_deletion_of_version_2_applies_to_the_versions_before_it()
    {
        var (pc, _, entry) = await NewDevicesWithEntryAsync();
        var date = pc.Vault.Find(entry.Id)!.UpdatedAt;
        string Trace(DateTimeOffset deletedAt)
        {
            return TestCryptoService.Seal($$"""{"version":2,"entries":[],"deleted":[{"id":"{{entry.Id}}","deletedAt":"{{deletedAt:O}}"}]}""");
        }

        Assert.False(await pc.Vault.MergeAsync(Trace(date.AddSeconds(-1)), Token));
        Assert.NotNull(pc.Vault.Find(entry.Id));
        Assert.True(await pc.Vault.MergeAsync(Trace(date.AddSeconds(1)), Token));
        Assert.Null(pc.Vault.Find(entry.Id));
    }

    [Fact]
    public async Task A_change_made_after_a_wrong_clock_is_still_the_latest()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync(DateTimeOffset.UtcNow.AddYears(1));
        await phone.Vault.UpdateAsync(entry with { Password = "changed" }, cancellationToken: Token);

        await SynchronizeAsync(pc, phone);

        Assert.Equal("changed", pc.Vault.Find(entry.Id)!.Password);
        Assert.Empty(pc.Vault.Find(entry.Id)!.OtherVersions);
    }

    [Fact]
    public async Task Two_versions_with_the_same_date_are_both_kept()
    {
        var date = DateTimeOffset.UtcNow;
        var entry = NewEntry("Entry") with { UpdatedAt = date, Password = "first" };
        var pc = await NewDeviceAsync(Seal(entry));
        var phone = await NewDeviceAsync(Seal(entry with { Password = "second" }));

        await SynchronizeAsync(pc, phone);

        Assert.Equal(await ReadAsync(pc), await ReadAsync(phone));
        var merged = pc.Vault.Find(entry.Id)!;
        Assert.Equal(["first", "second"], merged.GetPasswords());

        // Replacing one of them does not drop the other one
        await pc.Vault.UpdateAsync(merged with { Password = "third" }, cancellationToken: Token);
        await SynchronizeAsync(pc, phone);
        await SynchronizeAsync(pc, phone);
        Assert.Equal(["third", "second"], phone.Vault.Find(entry.Id)!.GetPasswords());
    }

    [Fact]
    public async Task Merging_a_vault_already_known_stores_nothing()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await pc.Vault.UpdateAsync(entry with { Password = "changed" }, cancellationToken: Token);
        var stored = await pc.Storage.LoadAsync(Token);

        Assert.False(await pc.Vault.MergeAsync((await phone.Storage.LoadAsync(Token))!, Token));

        Assert.Equal(stored, await pc.Storage.LoadAsync(Token));
    }

    [Fact]
    public async Task A_merge_that_cannot_be_read_or_stored_changes_nothing()
    {
        var (pc, phone) = await NewDevicesAsync();
        await pc.Vault.AddAsync(NewEntry("From the PC"), Token);
        await phone.Vault.AddAsync(NewEntry("From the phone"), Token);
        var remote = (await phone.Storage.LoadAsync(Token))!;
        var stored = await pc.Storage.LoadAsync(Token);

        var damaged = await Assert.ThrowsAsync<VaultException>(() => pc.Vault.MergeAsync(TestCryptoService.Seal("{"), Token));
        pc.Storage.FailWrites = true;
        var failed = await Assert.ThrowsAsync<VaultException>(() => pc.Vault.MergeAsync(remote, Token));

        Assert.Equal(VaultErrorCode.InvalidContent, damaged.Code);
        Assert.Equal(VaultErrorCode.StorageFailed, failed.Code);
        Assert.Equal(["From the PC"], Labels(pc));
        Assert.Equal(stored, await pc.Storage.LoadAsync(Token));
    }

    [Fact]
    public async Task Changes_that_follow_the_same_version_get_dates_far_apart()
    {
        // The clocks are behind: only the random part tells the dates of the devices apart
        var previous = DateTimeOffset.UtcNow.AddYears(1);
        var entry = NewEntry("Entry") with { UpdatedAt = previous };
        var delays = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            var device = await NewDeviceAsync(Seal(entry));
            await device.Vault.UpdateAsync(entry with { Password = "changed" }, cancellationToken: Token);
            delays.Add((device.Vault.Find(entry.Id)!.UpdatedAt - previous).TotalMilliseconds);
        }

        Assert.All(delays, delay => Assert.InRange(delay, 0.0001, 100));
        Assert.True(delays.Max() - delays.Min() > 20);
    }

    /// <summary>
    /// Random changes and merges on three devices: they must all end with the same content, and a password can only
    /// disappear when a device that knew it replaced or deleted it.
    /// </summary>
    [Fact]
    public async Task Three_devices_always_end_with_the_same_content_and_lose_nothing()
    {
        var choices = 0;
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var devices = new[] { await NewDeviceAsync(), await NewDeviceAsync(), await NewDeviceAsync() };
            // For each password, the ones it replaced; a password is only given up by a device that sees it
            var givenUp = new HashSet<string>();
            var typed = new HashSet<string>();
            for (var step = 0; step < 25; step++)
            {
                var device = devices[random.Next(3)];
                var entries = device.Vault.Search(null);
                var entry = entries.Count == 0 ? null : entries[random.Next(entries.Count)];
                var password = $"{seed}-{step}";
                switch (random.Next(6))
                {
                    case 0 when entries.Count < 3:
                        await device.Vault.AddAsync(NewEntry("Entry") with { Password = password }, Token);
                        typed.Add(password);
                        break;
                    case 1 or 2 when entry is not null:
                        await device.Vault.UpdateAsync(entry with { Password = password }, cancellationToken: Token);
                        typed.Add(password);
                        givenUp.Add(entry.Password);
                        break;
                    case 3 when entry is not null && random.Next(3) == 0:
                        await device.Vault.DeleteAsync(entry.Id, Token);
                        givenUp.UnionWith(entry.GetPasswords());
                        break;
                    case 4 when entries.FirstOrDefault(item => item.OtherVersions.Count > 0) is { } several:
                        var versions = several.GetVersions().ToList();
                        var kept = versions[random.Next(versions.Count)];
                        await device.Vault.KeepVersionAsync(several, kept, Token);
                        givenUp.UnionWith(several.GetPasswords().Where(other => other != kept.Password));
                        choices++;
                        break;
                    default:
                        await MergeAsync(device, devices[random.Next(3)]);
                        break;
                }
            }

            // Twice: the first round brings everything to the last device, the second one brings it back
            for (var round = 0; round < 2; round++)
            {
                foreach (var target in devices)
                {
                    foreach (var source in devices)
                    {
                        await MergeAsync(target, source);
                    }
                }
            }

            var content = await ReadAsync(devices[0]);
            Assert.Equal(content, await ReadAsync(devices[1]));
            Assert.Equal(content, await ReadAsync(devices[2]));
            var visible = devices[0].Vault.Search(null).SelectMany(entry => entry.GetPasswords()).ToHashSet();
            Assert.Empty(typed.Except(givenUp).Except(visible));
        }

        Assert.True(choices > 20);
    }

    private static async Task<(Device Pc, Device Phone)> NewDevicesAsync()
    {
        return (await NewDeviceAsync(), await NewDeviceAsync());
    }

    /// <summary>
    /// Two devices that already have the same entry.
    /// </summary>
    private static async Task<(Device Pc, Device Phone, PasswordEntry Entry)> NewDevicesWithEntryAsync(DateTimeOffset? updatedAt = null)
    {
        var entry = NewEntry("Entry");
        var file = Seal(entry with { UpdatedAt = updatedAt ?? entry.UpdatedAt });
        return (await NewDeviceAsync(file), await NewDeviceAsync(file), entry);
    }

    /// <summary>
    /// Two synchronised devices with an entry that each one changed: the version of the phone is shown first.
    /// </summary>
    private static async Task<(Device Pc, Device Phone, Guid Id)> NewDevicesWithTwoVersionsAsync()
    {
        var (pc, phone, entry) = await NewDevicesWithEntryAsync();
        await pc.Vault.UpdateAsync(entry with { Password = "from the PC" }, cancellationToken: Token);
        await WaitForNextDateAsync();
        await phone.Vault.UpdateAsync(entry with { Password = "from the phone" }, cancellationToken: Token);
        await SynchronizeAsync(pc, phone);
        return (pc, phone, entry.Id);
    }

    private static Task KeepAsync(Device device, Guid id, string password)
    {
        var entry = device.Vault.Find(id)!;
        return device.Vault.KeepVersionAsync(entry, entry.GetVersions().Single(version => version.Password == password), Token);
    }

    private static async Task<Device> NewDeviceAsync(string? file = null)
    {
        var storage = new MemoryVaultStorage();
        if (file is not null)
        {
            await storage.SaveAsync(file, Token);
        }

        var vault = new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());
        await vault.UnlockAsync(TestCryptoService.Passphrase, Token);
        return new Device(vault, storage);
    }

    private static string Seal(PasswordEntry entry)
    {
        var json = JsonSerializer.Serialize(entry, JsonSerializerOptions.Web);
        return TestCryptoService.Seal($$"""{"version":3,"entries":[{{json}}],"deleted":[]}""");
    }

    private static async Task MergeAsync(Device target, Device source)
    {
        await target.Vault.MergeAsync((await source.Storage.LoadAsync(Token))!, Token);
    }

    private static async Task SynchronizeAsync(Device first, Device second)
    {
        await MergeAsync(first, second);
        await MergeAsync(second, first);
    }

    /// <summary>
    /// Read the stored content of a device, whatever the order of its lists.
    /// </summary>
    private static async Task<string> ReadAsync(Device device)
    {
        var content = JsonNode.Parse(TestCryptoService.Unseal((await device.Storage.LoadAsync(Token))!))!;
        return string.Join('\n', new[] { "entries", "deleted" }.Select(name =>
            string.Join('\n', content[name]!.AsArray().Select(item => item!.ToJsonString()).Order(StringComparer.Ordinal))));
    }

    private static IEnumerable<string> Labels(Device device)
    {
        return device.Vault.Search(null).Select(entry => entry.Label).Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// The dates have a random part of less than a millisecond.
    /// </summary>
    private static Task WaitForNextDateAsync()
    {
        // More than the random part of the dates
        return Task.Delay(150, Token);
    }

    private static PasswordEntry NewEntry(string label)
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = label, Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }

    private sealed record Device(VaultService Vault, MemoryVaultStorage Storage);
}

internal static class PasswordEntryTestExtensions
{
    public static IEnumerable<string> GetPasswords(this PasswordEntry entry)
    {
        return entry.OtherVersions.Select(version => version.Password).Prepend(entry.Password);
    }
}

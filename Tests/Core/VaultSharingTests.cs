using System.Text.Json;

namespace Vault.Tests.Core;

public sealed class VaultSharingTests
{
    private const string Inbox = "share--camille";
    private readonly MemoryVaultRemote _remote = new();
    private readonly TestDevice _alex;
    private readonly TestDevice _camille;

    public VaultSharingTests()
    {
        BrowserContext.Use();
        _alex = new TestDevice(_remote);
        _camille = new TestDevice(_remote);
    }

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_copy_is_received_and_added_to_the_vault_of_the_recipient()
    {
        await StartAsync();
        var entry = await AddAsync(_alex, "Netflix");
        await SendAsync(entry);

        var share = Assert.Single(await ReceiveAsync());
        Assert.Equal(("Netflix", "secret-value", "Alex"), (share.Label, share.Password, share.Sender.Name));
        Assert.Null(share.Description);
        Assert.Equal(ShareTrust.Unknown, _camille.Vault.GetTrust(share.Sender));

        await AcceptAsync(share);

        var received = Assert.Single(_camille.Vault.Search(null));
        Assert.Equal(("Netflix", "user", "secret-value", "https://example.test"), (received.Label, received.Username, received.Password, received.Url));
        Assert.Empty(_camille.Manager.Shares);
        Assert.Empty(_remote.Folders[Inbox]);
        Assert.Equal("secret-value", Assert.Single(_alex.Vault.Search(null)).Password);
    }

    [Fact]
    public async Task The_notes_are_only_sent_when_asked()
    {
        await StartAsync();
        var entry = await AddAsync(_alex, "Netflix");
        await _alex.Manager.ShareAsync(await ConfirmAsync(_alex, "Camille"), entry.Id, includesDescription: true, Token);

        Assert.Equal("private notes", Assert.Single(await ReceiveAsync()).Description);
    }

    [Fact]
    public async Task Nothing_readable_is_left_in_the_remote_folder()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));

        var file = Assert.Single(_remote.Folders[Inbox]).Value;

        Assert.All(["Netflix", "secret-value", "Alex", "example.test"], text => Assert.DoesNotContain(text, file, StringComparison.OrdinalIgnoreCase));
        var published = _remote.Folders[VaultSharing.KeysFolder]["alex.enc"];
        Assert.DoesNotContain(_alex.Vault.ShareKeys!.EncryptionPrivateKey, published, StringComparison.Ordinal);
        Assert.DoesNotContain(_alex.Vault.ShareKeys!.SigningPrivateKey, published, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_exchange_asks_nothing_and_keeps_the_other_person()
    {
        await StartAsync();
        var entry = await AddAsync(_alex, "Netflix");
        var recipient = Assert.Single(await _alex.Manager.ListRecipientsAsync(Token));
        Assert.Equal(ShareTrust.Unknown, _alex.Vault.GetTrust(recipient));

        await _alex.Manager.ShareAsync(recipient, entry.Id, false, Token);
        var share = Assert.Single(await ReceiveAsync());
        await _camille.Manager.AcceptShareAsync(share, null, Token);

        Assert.Equal(ShareTrust.Confirmed, _alex.Vault.GetTrust(recipient));
        Assert.Equal(ShareTrust.Confirmed, _camille.Vault.GetTrust(share.Sender));
    }

    [Fact]
    public async Task Nothing_is_sent_to_nor_accepted_from_somebody_whose_keys_or_name_changed()
    {
        await StartAsync();
        var entry = await AddAsync(_alex, "Netflix");
        var camille = await ConfirmAsync(_alex, "Camille");
        var replaced = await NewIdentityAsync("Camille");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _alex.Manager.ShareAsync(replaced, entry.Id, false, Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _alex.Manager.ShareAsync(camille with { Name = "Dominique" }, entry.Id, false, Token));
        Assert.Empty(_remote.Folders[Inbox]);

        // Camille knew somebody else under the name of Alex
        await _camille.Vault.ConfirmIdentityAsync(await NewIdentityAsync("Alex"), Token);
        await SendAsync(entry);
        var share = Assert.Single(await ReceiveAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _camille.Manager.AcceptShareAsync(share, null, Token));
        Assert.Empty(_camille.Vault.Search(null));

        await _camille.Vault.ConfirmIdentityAsync(share.Sender, Token);
        await _camille.Manager.AcceptShareAsync(share, null, Token);
        Assert.Single(_camille.Vault.Search(null));
    }

    [Fact]
    public async Task Other_keys_or_another_name_must_be_confirmed_again()
    {
        await StartAsync();
        var camille = await ConfirmAsync(_alex, "Camille");
        var other = await new TestShareCrypto().CreateKeysAsync(Token);
        var (alex, vault) = (_alex.Vault.ShareIdentity!, _alex.Vault);

        Assert.Equal(ShareTrust.Confirmed, vault.GetTrust(camille with { Name = " CAMILLE" }));
        Assert.Equal(ShareTrust.Changed, vault.GetTrust(new ShareIdentity("Camille", other.EncryptionKey, other.SigningKey)));
        Assert.Equal(ShareTrust.Changed, vault.GetTrust(camille with { SigningKey = other.SigningKey }));
        Assert.Equal(ShareTrust.Renamed, vault.GetTrust(camille with { Name = "Dominique" }));
        Assert.Equal(ShareTrust.Unknown, vault.GetTrust(alex));
    }

    [Fact]
    public async Task Replaced_public_keys_are_published_again()
    {
        await StartAsync();
        var published = _remote.Folders[VaultSharing.KeysFolder]["camille.enc"];
        _remote.Folders[VaultSharing.KeysFolder]["camille.enc"] = _remote.Folders[VaultSharing.KeysFolder]["alex.enc"];

        // Under the name of somebody else, the keys are not proposed
        Assert.Empty(await _alex.Manager.ListRecipientsAsync(Token));
        await _camille.Manager.SynchronizeAsync();

        Assert.Equal(published, _remote.Folders[VaultSharing.KeysFolder]["camille.enc"]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"name":"Dominique","encryptionKey":"AAAA","signingKey":"AAAA"}""")]
    [InlineData("""{"name":"Dominique"}""")]
    public async Task Invalid_public_keys_are_ignored(string file)
    {
        await StartAsync();
        _remote.Folders[VaultSharing.KeysFolder]["dominique.enc"] = file;

        Assert.Equal("Camille", Assert.Single(await _alex.Manager.ListRecipientsAsync(Token)).Name);
    }

    [Fact]
    public async Task Files_that_cannot_be_read_are_reported_and_can_be_removed()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));
        var inbox = _remote.Folders[Inbox];
        var file = Assert.Single(inbox).Value;
        inbox["altered.enc"] = file.Replace("\"iv\":\"", "\"iv\":\"AAAA", StringComparison.Ordinal);
        inbox["text.enc"] = "anything";
        inbox["large.enc"] = new string('a', 300 * 1024);
        // Written for somebody else
        inbox["other.enc"] = await new TestShareCrypto().SealAsync(GetContent(_alex.Vault.ShareIdentity!, "x"), _alex.Vault.ShareKeys!, _alex.Vault.ShareKeys!.EncryptionKey, Token);

        Assert.Single(await ReceiveAsync());
        Assert.Equal(4, _camille.Manager.UnreadableShares.Count);
        Assert.Equal(VaultSyncState.Synchronized, _camille.Manager.State);

        await _camille.Manager.RemoveUnreadableSharesAsync(Token);

        Assert.Equal(file, Assert.Single(inbox).Value);
    }

    [Fact]
    public async Task A_forged_sender_is_not_read()
    {
        await StartAsync();
        var crypto = new TestShareCrypto();
        var forger = await crypto.CreateKeysAsync(Token);
        var camilleKey = _camille.Vault.ShareKeys!.EncryptionKey;
        await _alex.Vault.ConfirmIdentityAsync(_camille.Vault.ShareIdentity!, Token);

        // The keys of Alex, signed by somebody else; then a copy that Alex signed for another recipient
        _remote.Folders[Inbox]["forged.enc"] = await crypto.SealAsync(GetContent(_alex.Vault.ShareIdentity!, camilleKey), forger, camilleKey, Token);
        _remote.Folders[Inbox]["forwarded.enc"] = await crypto.SealAsync(GetContent(_alex.Vault.ShareIdentity!, forger.EncryptionKey), _alex.Vault.ShareKeys!, camilleKey, Token);

        Assert.Empty(await ReceiveAsync());
        Assert.Equal(2, _camille.Manager.UnreadableShares.Count);
    }

    [Fact]
    public async Task A_copy_put_back_is_never_added_twice()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));
        var (name, file) = Assert.Single(_remote.Folders[Inbox]);
        await AcceptAsync(Assert.Single(await ReceiveAsync()));

        _remote.Folders[Inbox][name] = file;
        Assert.Empty(await ReceiveAsync());
        Assert.Empty(_remote.Folders[Inbox]);

        // Not even once the entry is deleted
        await _camille.Vault.DeleteAsync(Assert.Single(_camille.Vault.Search(null)).Id, Token);
        _remote.Folders[Inbox][name] = file;
        Assert.Empty(await ReceiveAsync());
        Assert.Empty(_camille.Vault.Search(null));
    }

    [Fact]
    public async Task A_new_copy_updates_the_entry_or_is_added_next_to_it()
    {
        await StartAsync();
        var entry = await AddAsync(_alex, "Netflix");
        await SendAsync(entry);
        await AcceptAsync(Assert.Single(await ReceiveAsync()));
        var own = Assert.Single(_camille.Vault.Search(null));
        await _camille.Vault.UpdateAsync(own with { Label = "Films", Description = "my notes" }, own.UpdatedAt, Token);

        await _alex.Vault.UpdateAsync(entry with { Password = "changed-value" }, cancellationToken: Token);
        await SendAsync(entry);
        var share = Assert.Single(await ReceiveAsync());
        var known = _camille.Vault.FindSharedEntry(share);
        Assert.Equal(own.Id, known?.Id);
        Assert.Equal(own.Id, await _camille.Manager.AcceptShareAsync(share, known!.Id, Token));

        var updated = Assert.Single(_camille.Vault.Search(null));
        Assert.Equal(("Films", "changed-value", "my notes"), (updated.Label, updated.Password, updated.Description));
        await _camille.Manager.SynchronizeAsync();
        Assert.Empty(_remote.Folders[Inbox]);

        await SendAsync(entry);
        await AcceptAsync(Assert.Single(await ReceiveAsync()));
        Assert.Equal(2, _camille.Vault.Search(null).Count);
    }

    [Fact]
    public async Task Only_the_latest_waiting_copy_of_an_entry_is_shown()
    {
        await StartAsync();
        var entry = await AddAsync(_alex, "Netflix");
        await SendAsync(entry);
        await _alex.Vault.UpdateAsync(entry with { Password = "changed-value" }, cancellationToken: Token);
        await SendAsync(entry);
        Assert.Equal(2, _remote.Folders[Inbox].Count);

        var share = Assert.Single(await ReceiveAsync());
        Assert.Equal("changed-value", share.Password);
        await AcceptAsync(share);

        Assert.Empty(await ReceiveAsync());
        Assert.Empty(_remote.Folders[Inbox]);
        Assert.Equal("changed-value", Assert.Single(_camille.Vault.Search(null)).Password);
    }

    [Fact]
    public async Task A_refused_copy_is_deleted()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));
        var share = Assert.Single(await ReceiveAsync());

        _remote.IsReachable = false;
        await Assert.ThrowsAsync<VaultException>(() => _camille.Manager.RefuseShareAsync(share, Token));
        Assert.Single(_camille.Manager.Shares);
        _remote.IsReachable = true;
        await _camille.Manager.RefuseShareAsync(share, Token);

        Assert.Empty(_remote.Folders[Inbox]);
        Assert.Empty(await ReceiveAsync());
        Assert.Empty(_camille.Vault.Search(null));
    }

    [Fact]
    public async Task A_copy_can_be_accepted_while_the_router_does_not_answer()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));
        var share = Assert.Single(await ReceiveAsync());
        _remote.IsReachable = false;

        await AcceptAsync(share);
        Assert.Single(_camille.Vault.Search(null));
        Assert.Empty(_camille.Manager.Shares);

        _remote.IsReachable = true;
        Assert.Empty(await ReceiveAsync());
        Assert.Empty(_remote.Folders[Inbox]);
    }

    [Fact]
    public async Task The_copies_received_are_forgotten_when_the_vault_is_locked()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));
        Assert.Single(await ReceiveAsync());

        _camille.Vault.Lock();

        Assert.Empty(_camille.Manager.Shares);
    }

    [Fact]
    public async Task The_devices_of_a_user_have_the_same_keys_and_accept_a_copy_once()
    {
        await StartAsync();
        var phone = new TestDevice(_remote);
        await StartAsync(phone, "Camille");
        Assert.Equal(_camille.Vault.ShareKeys, phone.Vault.ShareKeys);

        await SendAsync(await AddAsync(_alex, "Netflix"));
        var onComputer = Assert.Single(await ReceiveAsync());
        await phone.Manager.SynchronizeAsync();
        var onPhone = Assert.Single(phone.Manager.Shares);
        await AcceptAsync(onComputer);
        await phone.Vault.ConfirmIdentityAsync(onPhone.Sender, Token);
        await phone.Manager.AcceptShareAsync(onPhone, null, Token);
        await phone.Manager.SynchronizeAsync();
        await _camille.Manager.SynchronizeAsync();
        await phone.Manager.SynchronizeAsync();

        Assert.Equal(share(_camille), share(phone));
        static (Guid, int) share(TestDevice device)
        {
            var entry = Assert.Single(device.Vault.Search(null));
            return (entry.Id, entry.OtherVersions.Count);
        }
    }

    [Fact]
    public async Task Two_devices_that_created_keys_at_the_same_time_keep_the_oldest_ones()
    {
        var crypto = new TestShareCrypto();
        var first = new VaultShareState(await crypto.CreateKeysAsync(Token), [new ConfirmedIdentity(await NewIdentityAsync("Zoe"), DateTimeOffset.UtcNow)]);
        var second = new VaultShareState((await crypto.CreateKeysAsync(Token)) with { CreatedAt = first.Keys!.CreatedAt.AddMinutes(1) }, [new ConfirmedIdentity(await NewIdentityAsync("Lou"), DateTimeOffset.UtcNow)]);

        var (merged, reversed) = (VaultShareState.Merge(first, second)!, VaultShareState.Merge(second, first)!);

        Assert.Equal(first.Keys, merged.Keys);
        Assert.Equal(first.Keys, reversed.Keys);
        Assert.Equal(["Lou", "Zoe"], merged.Confirmed.Select(item => item.Identity.Name).Order());
        Assert.Equal(2, reversed.Confirmed.Count);
        Assert.Equal(first, VaultShareState.Merge(null, first));
    }

    [Fact]
    public async Task A_renamed_user_keeps_the_same_keys_and_receives_what_was_sent_to_the_former_name()
    {
        await StartAsync();
        await SendAsync(await AddAsync(_alex, "Netflix"));
        // The file of another person who would use the same folder is not moved
        _remote.Folders[Inbox]["other.enc"] = """{"recipientKey":"somebody else"}""";

        await _camille.Manager.ChangeAsync(TestCryptoService.Passphrase, VaultUser.Parse("Dominique"), null, Token);
        var share = Assert.Single(await ReceiveAsync());

        Assert.Equal(["alex.enc", "dominique.enc"], _remote.Folders[VaultSharing.KeysFolder].Keys);
        Assert.Equal("other.enc", Assert.Single(_remote.Folders[Inbox]).Key);
        Assert.Single(_remote.Folders["share--dominique"]);
        await AcceptAsync(share);
        var renamed = Assert.Single(await _alex.Manager.ListRecipientsAsync(Token));
        Assert.Equal(ShareTrust.Renamed, _alex.Vault.GetTrust(renamed));
    }

    [Fact]
    public async Task A_failure_of_the_sharing_does_not_stop_the_synchronisation()
    {
        await StartAsync();
        _remote.RefusedFolder = VaultSharing.KeysFolder;

        await _camille.Manager.SynchronizeAsync();

        Assert.Equal(VaultSyncState.Synchronized, _camille.Manager.State);
        Assert.Equal(VaultErrorCode.RemoteFailed, _camille.Manager.SharingProblem);
        _remote.RefusedFolder = null;
        await _camille.Manager.SynchronizeAsync();
        Assert.Null(_camille.Manager.SharingProblem);
    }

    [Fact]
    public async Task The_backup_of_somebody_else_does_not_replace_the_keys_of_the_user()
    {
        await StartAsync();
        var keys = _camille.Vault.ShareKeys;

        await _camille.Vault.ImportAsync(VaultUser.Parse("Camille")!, await _alex.Vault.ExportAsync(Token), TestCryptoService.Passphrase, Token);

        Assert.Equal(keys, _camille.Vault.ShareKeys);
    }

    [Fact]
    public async Task The_code_is_shown_in_groups_and_changes_with_the_keys()
    {
        var sharing = new VaultSharing(_alex.Vault, _remote, new TestShareCrypto());
        var (first, second) = (await NewIdentityAsync("Lou"), await NewIdentityAsync("Lou"));

        var code = await sharing.GetCodeAsync(first, Token);

        Assert.Matches("^[0-9]{4}( [0-9]{4}){3}$", code);
        Assert.Equal(code, await sharing.GetCodeAsync(first with { Name = "Zoe" }, Token));
        Assert.NotEqual(code, await sharing.GetCodeAsync(second, Token));
    }

    /// <summary>
    /// The same fixture is read by <c>vaultSharing.test.mjs</c>: the two implementations open the files of each other.
    /// </summary>
    [Fact]
    public async Task The_files_of_the_browser_are_opened_by_another_implementation()
    {
        using var fixture = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Vectors", "share.json"), Token));
        var root = fixture.RootElement;
        var recipient = root.GetProperty("recipient").Deserialize<ShareKeys>(JsonSerializerOptions.Web)!;
        var crypto = new TestShareCrypto();

        foreach (var file in new[] { "sealedByBrowser", "sealedByDotnet" })
        {
            Assert.Equal(root.GetProperty("content").GetString(), (await crypto.OpenAsync(root.GetProperty(file).GetString()!, recipient, Token)).TrimEnd());
        }

        Assert.Equal(root.GetProperty("code").GetString(), await crypto.GetCodeAsync(new ShareIdentity("a", recipient.EncryptionKey, recipient.SigningKey), Token));
    }

    private static string GetContent(ShareIdentity sender, string recipientKey)
    {
        return JsonSerializer.Serialize(
            new { version = 1, id = Guid.NewGuid(), sentAt = DateTimeOffset.UtcNow, sender, recipientKey, entryId = Guid.NewGuid(), label = "Forged", password = "forged" },
            JsonSerializerOptions.Web);
    }

    private static async Task<ShareIdentity> NewIdentityAsync(string name)
    {
        var keys = await new TestShareCrypto().CreateKeysAsync(Token);
        return new ShareIdentity(name, keys.EncryptionKey, keys.SigningKey);
    }

    private static async Task StartAsync(TestDevice device, string name)
    {
        await Task.Yield();
        await device.Vault.CreateAsync(VaultUser.Parse(name)!, TestCryptoService.Passphrase, Token);
        await device.Manager.EnableAsync("PC", "account", "throwaway", Token);
        await device.Manager.SynchronizeAsync();
    }

    private async Task StartAsync()
    {
        await StartAsync(_alex, "Alex");
        await StartAsync(_camille, "Camille");
    }

    private static async Task<PasswordEntry> AddAsync(TestDevice device, string label)
    {
        var now = DateTimeOffset.UtcNow;
        var entry = new PasswordEntry
        {
            Id = Guid.NewGuid(),
            Label = label,
            Username = "user",
            Password = "secret-value",
            Url = "https://example.test",
            Description = "private notes",
            CreatedAt = now,
            UpdatedAt = now
        };
        await device.Vault.AddAsync(entry, Token);
        return entry;
    }

    private static async Task<ShareIdentity> ConfirmAsync(TestDevice device, string name)
    {
        var identity = Assert.Single(await device.Manager.ListRecipientsAsync(Token), identity => identity.Name == name);
        await device.Vault.ConfirmIdentityAsync(identity, Token);
        return identity;
    }

    private async Task SendAsync(PasswordEntry entry)
    {
        await _alex.Manager.ShareAsync(await ConfirmAsync(_alex, "Camille"), entry.Id, includesDescription: false, Token);
    }

    private async Task<IReadOnlyList<ReceivedShare>> ReceiveAsync()
    {
        await _camille.Manager.SynchronizeAsync();
        return _camille.Manager.Shares;
    }

    private async Task AcceptAsync(ReceivedShare share)
    {
        await _camille.Vault.ConfirmIdentityAsync(share.Sender, Token);
        await _camille.Manager.AcceptShareAsync(share, null, Token);
        await _camille.Manager.SynchronizeAsync();
    }
}

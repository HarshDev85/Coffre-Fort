namespace Vault.Tests.Core;

public sealed class VaultRenamingTests
{
    private const string NewPassphrase = "another test phrase";
    private static readonly VaultUser _elodie = VaultUser.Parse("Élodie")!;
    private static readonly VaultUser _camille = VaultUser.Parse("Camille")!;
    private static readonly VaultUser _marc = VaultUser.Parse("Marc")!;
    private readonly MemoryVaultRemote _remote = new();

    public VaultRenamingTests()
    {
        BrowserContext.Use();
    }

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Vault_is_opened_with_the_new_name_and_the_same_passphrase()
    {
        var pc = await NewDeviceAsync("PC", isSynchronized: false);
        await pc.Vault.AddAsync(NewEntry("Kept"), Token);
        var crypto = pc.Crypto;

        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await pc.Vault.AddAsync(NewEntry("After"), Token);

        Assert.Equal("Camille", pc.Vault.User!.Name);
        Assert.Single(crypto.Keys);
        pc.Vault.Lock();
        var error = await Assert.ThrowsAsync<VaultException>(() => pc.Vault.UnlockAsync(_elodie, TestCryptoService.Passphrase, Token));
        Assert.Equal(VaultErrorCode.VaultNotFound, error.Code);
        await pc.Vault.UnlockAsync(_camille, TestCryptoService.Passphrase, Token);
        Assert.Equal(["After", "Kept"], Labels(pc));
        Assert.Equal(0, _remote.Requests);
    }

    [Fact]
    public async Task Name_and_passphrase_are_changed_together()
    {
        var pc = await NewDeviceAsync("PC");

        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, NewPassphrase, Token);
        await pc.Manager.SynchronizeAsync();

        Assert.Equal(VaultSyncState.Synchronized, pc.Manager.State);
        Assert.Equal([pc.FileName], _remote.Folders["camille"].Keys);
        Assert.False(_remote.Folders.ContainsKey("elodie"));
        Assert.Contains("Camille", TestCryptoService.Unseal(_remote.Folders["camille"][pc.FileName], NewPassphrase), StringComparison.Ordinal);
        Assert.Empty(pc.Settings[_camille]!.FormerFolders!);
    }

    [Fact]
    public async Task Only_the_way_to_write_the_name_changes()
    {
        var pc = await NewDeviceAsync("PC");

        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, VaultUser.Parse("ELODIE"), null, Token);
        await pc.Manager.SynchronizeAsync();

        Assert.Equal("ELODIE", pc.Vault.User!.Name);
        Assert.Equal([pc.FileName], _remote.Folders["elodie"].Keys);
        Assert.Null(pc.Settings[_elodie]!.FormerFolders);
    }

    [Theory]
    [InlineData("wrong passphrase", false, false, true, VaultErrorCode.DecryptionFailed)]
    [InlineData(TestCryptoService.Passphrase, true, false, true, VaultErrorCode.UserNameTaken)]
    [InlineData(TestCryptoService.Passphrase, false, true, true, VaultErrorCode.UserNameTaken)]
    [InlineData(TestCryptoService.Passphrase, false, false, false, VaultErrorCode.RemoteUnreachable)]
    public async Task Refused_renaming_changes_nothing(string passphrase, bool isTakenHere, bool isTakenOnRouter, bool isReachable, VaultErrorCode code)
    {
        var pc = await NewDeviceAsync("PC");
        var file = pc.Vault.GetStoredFile(_elodie);
        var settings = pc.Settings[_elodie];
        if (isTakenHere)
        {
            await pc.Storage.SaveAsync(_camille, "vault of somebody else", Token);
        }

        if (isTakenOnRouter)
        {
            _remote.Folders["camille"] = new() { ["Other-1a2b.enc"] = "vault of somebody else" };
        }

        _remote.IsReachable = isReachable;
        var error = await Assert.ThrowsAnyAsync<Exception>(() => pc.Manager.ChangeAsync(passphrase, _camille, NewPassphrase, Token));
        _remote.IsReachable = true;
        await pc.Manager.SynchronizeAsync();

        // The test encryption reports a wrong passphrase with its own exception
        Assert.Equal(code, error is VaultException vaultError ? vaultError.Code : VaultErrorCode.DecryptionFailed);
        Assert.Equal(_elodie, pc.Vault.User);
        Assert.Equal(file, pc.Vault.GetStoredFile(_elodie));
        Assert.Equal(settings, pc.Settings[_elodie]);
        Assert.Equal([pc.FileName], _remote.Folders["elodie"].Keys);
        Assert.Single(pc.Crypto.Keys);
    }

    [Fact]
    public async Task Device_that_was_away_follows_and_the_former_folder_is_deleted()
    {
        var pc = await NewDeviceAsync("PC");
        var phone = await NewDeviceAsync("Phone", pc);
        // A change starts an exchange: the phone is away from home
        _remote.IsReachable = false;
        await phone.Vault.AddAsync(NewEntry("From the phone"), Token);
        await SynchronizeAsync(phone);
        _remote.IsReachable = true;
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await pc.Vault.AddAsync(NewEntry("From the PC"), Token);
        await SynchronizeAsync(pc);

        var late = Assert.Single(pc.Manager.Devices);
        Assert.Equal("elodie", late.FormerFolder);
        Assert.Equal(["elodie"], pc.Settings[_camille]!.FormerFolders!);
        // The phone still has to read the new name there
        Assert.Equal(2, _remote.Folders["elodie"].Count);

        await SynchronizeAsync(phone, pc, phone);

        Assert.Equal("Camille", phone.Vault.User!.Name);
        Assert.Equal(["From the PC", "From the phone"], Labels(pc));
        Assert.Equal(["From the PC", "From the phone"], Labels(phone));
        Assert.False(_remote.Folders.ContainsKey("elodie"));
        Assert.Equal(2, _remote.Folders["camille"].Count);
        Assert.Null(Assert.Single(pc.Manager.Devices).FormerFolder);
        Assert.Empty(pc.Settings[_camille]!.FormerFolders!);
        Assert.Empty(phone.Settings[_camille]!.FormerFolders!);
        Assert.False(phone.Settings.ContainsKey(_elodie));
    }

    [Fact]
    public async Task Former_folder_that_holds_something_else_is_kept()
    {
        var pc = await NewDeviceAsync("PC");
        _remote.Folders["elodie"]["notes.txt"] = "not a vault";

        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await SynchronizeAsync(pc);

        Assert.True(_remote.Folders["elodie"].ContainsKey("notes.txt"));
    }

    [Fact]
    public async Task Device_that_missed_two_renamings_takes_the_last_name()
    {
        var pc = await NewDeviceAsync("PC");
        var tablet = await NewDeviceAsync("Tablet", pc);
        var phone = await NewDeviceAsync("Phone", pc);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await SynchronizeAsync(pc, tablet);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _marc, null, Token);
        await SynchronizeAsync(pc);
        Assert.Equal(2, pc.Manager.Devices.Select(device => device.FileName).Distinct().Count());
        Assert.Equal(2, pc.Manager.Devices.Count);

        await SynchronizeAsync(phone, tablet, pc, phone, tablet, pc);

        Assert.All([pc, tablet, phone], device => Assert.Equal("Marc", device.Vault.User!.Name));
        Assert.False(_remote.Folders.ContainsKey("elodie"));
        Assert.False(_remote.Folders.ContainsKey("camille"));
        Assert.Equal(3, _remote.Folders["marc"].Count);
    }

    [Fact]
    public async Task Former_name_can_be_taken_back_while_another_device_still_has_it()
    {
        var pc = await NewDeviceAsync("PC");
        var phone = await NewDeviceAsync("Phone", pc);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await SynchronizeAsync(pc);

        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _elodie, null, Token);
        await SynchronizeAsync(pc, phone, pc);

        Assert.Equal(_elodie, pc.Vault.User);
        Assert.Equal(_elodie, phone.Vault.User);
        Assert.Equal(2, _remote.Folders["elodie"].Count);
        Assert.False(_remote.Folders.ContainsKey("camille"));
    }

    [Fact]
    public async Task Last_of_two_simultaneous_renamings_wins()
    {
        var pc = await NewDeviceAsync("PC");
        var phone = await NewDeviceAsync("Phone", pc);
        // Neither exchanges between the two changes
        await pc.Vault.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await Task.Delay(150, Token);
        await phone.Vault.ChangeAsync(TestCryptoService.Passphrase, _marc, null, Token);

        await SynchronizeAsync(pc, phone, pc, phone, pc);

        Assert.Equal(_marc, pc.Vault.User);
        Assert.Equal(_marc, phone.Vault.User);
        Assert.False(_remote.Folders.ContainsKey("elodie"));
        Assert.False(_remote.Folders.ContainsKey("camille"));
        Assert.Equal(2, _remote.Folders["marc"].Count);
    }

    [Fact]
    public async Task Device_follows_once_it_has_the_new_passphrase()
    {
        var pc = await NewDeviceAsync("PC");
        var phone = await NewDeviceAsync("Phone", pc);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, NewPassphrase, Token);
        await SynchronizeAsync(pc, phone);
        Assert.Equal(_elodie, phone.Vault.User);
        Assert.Equal(VaultErrorCode.DecryptionFailed, Assert.Single(phone.Manager.Devices).Problem);

        await phone.Manager.AdoptPassphraseAsync(pc.FileName, NewPassphrase, Token);
        await SynchronizeAsync(phone, pc);

        Assert.Equal(_camille, phone.Vault.User);
        Assert.Equal(VaultSyncState.Synchronized, phone.Manager.State);
        Assert.False(_remote.Folders.ContainsKey("elodie"));
        Assert.Null(Assert.Single(pc.Manager.Devices).Problem);
    }

    [Fact]
    public async Task Device_where_the_new_name_belongs_to_somebody_else_keeps_the_former_one()
    {
        var pc = await NewDeviceAsync("PC");
        var phone = await NewDeviceAsync("Phone", pc);
        await phone.Storage.SaveAsync(_camille, "vault of somebody else", Token);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);

        await SynchronizeAsync(pc, phone);

        Assert.Equal(_elodie, phone.Vault.User);
        Assert.Equal(VaultSyncState.Failed, phone.Manager.State);
        Assert.Equal(VaultErrorCode.UserNameTaken, Assert.IsType<VaultException>(phone.Manager.LastError).Code);
        Assert.Equal("vault of somebody else", phone.Storage.Files[_camille]);

        // Another name, chosen on this device, is then taken by the other one
        await phone.Manager.ChangeAsync(TestCryptoService.Passphrase, _marc, null, Token);
        await SynchronizeAsync(phone, pc, phone, pc);
        Assert.Equal(_marc, pc.Vault.User);
        Assert.Equal(VaultSyncState.Synchronized, phone.Manager.State);
    }

    [Fact]
    public async Task Late_device_no_longer_used_is_removed_from_the_former_folder()
    {
        var pc = await NewDeviceAsync("PC");
        await NewDeviceAsync("Phone", pc);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        await SynchronizeAsync(pc);

        await pc.Manager.RemoveDeviceAsync(Assert.Single(pc.Manager.Devices), Token);
        await SynchronizeAsync(pc);

        Assert.Empty(pc.Manager.Devices);
        Assert.False(_remote.Folders.ContainsKey("elodie"));
        Assert.Empty(pc.Settings[_camille]!.FormerFolders!);
    }

    [Fact]
    public async Task Backup_of_somebody_else_does_not_rename_the_user_who_imports_it()
    {
        var pc = await NewDeviceAsync("PC", isSynchronized: false);
        await pc.Vault.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);
        var backup = await pc.Vault.ExportAsync(Token);

        await pc.Vault.ImportAsync(_marc, backup, TestCryptoService.Passphrase, Token);

        Assert.Equal(_marc, pc.Vault.User);
        Assert.Null(pc.Vault.PendingUser);
        Assert.DoesNotContain("Camille", TestCryptoService.Unseal(pc.Vault.GetStoredFile(_marc)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Backup_older_than_the_renaming_does_not_stop_the_other_devices_from_following()
    {
        var pc = await NewDeviceAsync("PC");
        var backup = await pc.Vault.ExportAsync(Token);
        var phone = await NewDeviceAsync("Phone", pc);
        await pc.Manager.ChangeAsync(TestCryptoService.Passphrase, _camille, null, Token);

        await pc.Vault.ImportAsync(_camille, backup, TestCryptoService.Passphrase, Token);
        await SynchronizeAsync(pc, phone);

        Assert.Equal(_camille, phone.Vault.User);
    }

    private static async Task SynchronizeAsync(params Device[] devices)
    {
        foreach (var device in devices)
        {
            await device.Manager.SynchronizeAsync();
        }
    }

    /// <summary>
    /// Create a device of the same user, with the vault of another device when there is one.
    /// </summary>
    private async Task<Device> NewDeviceAsync(string name, Device? source = null, bool isSynchronized = true)
    {
        await Task.Yield();
        var device = new Device(_remote);
        if (source is null)
        {
            await device.Vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        }
        else
        {
            await device.Vault.ImportAsync(_elodie, await source.Vault.ExportAsync(Token), TestCryptoService.Passphrase, Token);
        }

        if (isSynchronized)
        {
            await device.Manager.EnableAsync(name, "coffre", "throwaway-account", Token);
            await device.Manager.SynchronizeAsync();
        }

        return device;
    }

    private static IEnumerable<string> Labels(Device device)
    {
        return device.Vault.Search(null).Select(entry => entry.Label).Order(StringComparer.Ordinal);
    }

    private static PasswordEntry NewEntry(string label)
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = label, Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }

    private sealed class Device : IVaultSyncSettingsStorage
    {
        public Device(MemoryVaultRemote remote)
        {
            // Same rule as in vaultStorage.js
            Storage.OnRenamed = (user, newUser) =>
            {
                if (user != newUser && Settings.Remove(user, out var settings) && settings is not null)
                {
                    var formerFolders = (settings.FormerFolders ?? []).Where(folder => folder != user.Id && folder != newUser.Id);
                    Settings[newUser] = settings with { FormerFolders = [.. formerFolders, user.Id] };
                }
            };
            Vault = new VaultService(Storage, Crypto, new VaultEncryptionOptions());
            Manager = new VaultSyncManager(Vault, new VaultSynchronizer(Vault, remote), remote, this, TimeProvider.System);
        }

        public TestCryptoService Crypto { get; } = new();

        public MemoryVaultStorage Storage { get; } = new();

        public Dictionary<VaultUser, VaultSyncSettings?> Settings { get; } = [];

        public VaultService Vault { get; }

        public VaultSyncManager Manager { get; }

        public string FileName => Manager.Settings!.FileName;

        public Task<VaultSyncSettings?> LoadSettingsAsync(VaultUser user, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Settings.GetValueOrDefault(user));
        }

        public Task SaveSettingsAsync(VaultUser user, VaultSyncSettings? settings, CancellationToken cancellationToken = default)
        {
            Settings[user] = settings;
            return Task.CompletedTask;
        }
    }
}

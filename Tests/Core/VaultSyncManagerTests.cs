namespace Vault.Tests.Core;

public sealed class VaultSyncManagerTests
{
    private const string Password = "throwaway-account";
    private const string NewPassphrase = "another test phrase";
    private const string PhoneFile = "Android-1a2b.enc";
    private readonly TestCryptoService _crypto = new();
    private readonly MemoryVaultRemote _remote = new() { Password = Password };
    private readonly MemorySettingsStorage _settings = new();
    private readonly MemoryVaultStorage _storage = new();
    private readonly VaultService _vault;
    private readonly VaultSyncManager _manager;

    public VaultSyncManagerTests()
    {
        BrowserContext.Use();
        _vault = new VaultService(_storage, _crypto, new VaultEncryptionOptions());
        _manager = new VaultSyncManager(_vault, new VaultSynchronizer(_vault, _remote), new VaultSharing(_vault, _remote, new TestShareCrypto()), _remote, _settings, TimeProvider.System);
    }

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Nothing_is_sent_while_the_synchronisation_is_disabled()
    {
        await UnlockAsync();
        await _vault.AddAsync(NewEntry(), Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(VaultSyncState.Disabled, _manager.State);
        Assert.Equal(0, _remote.Requests);
    }

    [Fact]
    public async Task The_vault_is_sent_when_enabled_and_after_each_change()
    {
        await EnableAsync();
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
        Assert.NotNull(_manager.LastSuccess);

        await _vault.AddAsync(NewEntry(), Token);
        await WaitForAsync(() => _remote.Files.Values.SingleOrDefault() == _vault.GetStoredFile());

        Assert.Equal(_manager.Settings!.FileName, Assert.Single(_remote.Files).Key);
    }

    [Fact]
    public async Task The_changes_of_the_other_devices_are_received_when_the_vault_is_unlocked()
    {
        await EnableAsync();
        _vault.Lock();
        var phone = new VaultService(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions());
        await phone.UnlockAsync(TestCryptoService.Passphrase, Token);
        await phone.AddAsync(NewEntry(), Token);
        _remote.Files["Android-1a2b.enc"] = phone.GetStoredFile();

        await UnlockAsync();

        await WaitForAsync(() => _vault.Search(null).Count == 1);
    }

    [Fact]
    public async Task The_password_of_the_account_is_only_stored_encrypted()
    {
        await EnableAsync();

        Assert.DoesNotContain(Password, $"{_settings.Value}", StringComparison.Ordinal);
        Assert.Equal(Password, TestCryptoService.Unseal(_settings.Value!.ProtectedPassword));
        Assert.DoesNotContain(Password, TestCryptoService.Unseal(_vault.GetStoredFile()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, VaultErrorCode.RemoteUnauthorized)]
    [InlineData(false, VaultErrorCode.RemoteUnreachable)]
    public async Task An_account_that_does_not_work_is_not_stored(bool isReachable, VaultErrorCode code)
    {
        await UnlockAsync();
        _remote.IsReachable = isReachable;

        var error = await Assert.ThrowsAsync<VaultException>(() => _manager.EnableAsync("PC", "coffre", "wrong", Token));

        Assert.Equal(code, error.Code);
        Assert.Null(_settings.Value);
        Assert.Null(_manager.Settings);
    }

    [Fact]
    public async Task Changing_the_account_keeps_the_file_of_the_device()
    {
        await EnableAsync();
        var fileName = _manager.Settings!.FileName;
        _remote.Password = "changed";

        await _manager.EnableAsync("Other name", "coffre", "changed", Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(fileName, _manager.Settings!.FileName);
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
    }

    [Fact]
    public async Task An_unreachable_router_never_blocks_the_vault_and_the_next_exchange_catches_up()
    {
        await EnableAsync();
        _remote.IsReachable = false;

        await _vault.AddAsync(NewEntry(), Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(VaultSyncState.Failed, _manager.State);
        Assert.Equal(VaultErrorCode.RemoteUnreachable, Assert.IsType<VaultException>(_manager.LastError).Code);
        Assert.Single(_vault.Search(null));

        _remote.IsReachable = true;
        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
        Assert.Equal(_vault.GetStoredFile(), _remote.Files[_manager.Settings!.FileName]);
    }

    [Fact]
    public async Task The_password_is_asked_again_when_the_key_of_the_vault_changed()
    {
        await EnableAsync();
        _settings.Value = _settings.Value! with { ProtectedPassword = "encrypted with another key" };

        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.PasswordRequired, _manager.State);

        await _manager.EnableAsync("PC", "coffre", Password, Token);
        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
    }

    [Fact]
    public async Task The_passphrase_changed_on_another_device_is_taken_with_its_entries()
    {
        await EnableAsync();
        await _vault.AddAsync(NewEntry("From the PC"), Token);
        var phone = await AddPhoneAsync("From the phone");
        await _manager.SynchronizeAsync();
        Assert.Equal(new VaultSyncDevice(PhoneFile, null, VaultErrorCode.DecryptionFailed), Assert.Single(_manager.Devices));
        var states = new List<VaultSyncState>();
        _manager.Changed += () => states.Add(_manager.State);

        await _manager.AdoptPassphraseAsync(PhoneFile, NewPassphrase, Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(["From the PC", "From the phone"], Labels(_vault));
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
        Assert.Null(Assert.Single(_manager.Devices).Problem);
        Assert.DoesNotContain(VaultSyncState.PasswordRequired, states);
        // The other device can read the file of this one again, and its own file was not touched
        Assert.Equal(phone.GetStoredFile(), _remote.Files[PhoneFile]);
        await phone.MergeAsync(_remote.Files[_manager.Settings!.FileName], Token);
        Assert.Equal(["From the PC", "From the phone"], Labels(phone));

        _vault.Lock();
        await Assert.ThrowsAnyAsync<Exception>(UnlockAsync);
        await _vault.UnlockAsync(NewPassphrase, Token);
        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
    }

    [Theory]
    [InlineData(true, false, "wrong")]
    [InlineData(false, false, NewPassphrase)]
    [InlineData(true, true, NewPassphrase)]
    public async Task A_passphrase_that_cannot_be_taken_changes_nothing(bool isReachable, bool failWrites, string passphrase)
    {
        await EnableAsync();
        await _vault.AddAsync(NewEntry("From the PC"), Token);
        await AddPhoneAsync("From the phone");
        await _manager.SynchronizeAsync();
        var (storedFile, settings) = (_vault.GetStoredFile(), _settings.Value);
        _remote.IsReachable = isReachable;
        _storage.FailWrites = failWrites;

        await Assert.ThrowsAnyAsync<Exception>(() => _manager.AdoptPassphraseAsync(PhoneFile, passphrase, Token));

        Assert.Equal(storedFile, await _storage.LoadAsync(Token));
        Assert.Equal(storedFile, _vault.GetStoredFile());
        Assert.Equal(settings, _settings.Value);
        Assert.Equal(["From the PC"], Labels(_vault));
        Assert.Single(_crypto.Keys);
        _remote.IsReachable = true;
        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
    }

    [Fact]
    public async Task The_passphrase_is_changed_without_stopping_the_synchronisation()
    {
        await EnableAsync();
        await _vault.AddAsync(NewEntry("Kept"), Token);
        await _manager.SynchronizeAsync();
        var states = new List<VaultSyncState>();
        _manager.Changed += () => states.Add(_manager.State);

        await _manager.ChangeAsync(TestCryptoService.Passphrase, null, NewPassphrase, Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
        Assert.DoesNotContain(VaultSyncState.PasswordRequired, states);
        Assert.Equal(Password, TestCryptoService.Unseal(_settings.Value!.ProtectedPassword, NewPassphrase));
        // The other devices receive a file that has the new passphrase
        Assert.Contains("Kept", TestCryptoService.Unseal(_remote.Files[_manager.Settings!.FileName], NewPassphrase), StringComparison.Ordinal);
        Assert.Single(_crypto.Keys);
    }

    [Fact]
    public async Task The_passphrase_is_changed_when_the_synchronisation_is_disabled_or_the_router_unreachable()
    {
        await UnlockAsync();
        await _manager.ChangeAsync(TestCryptoService.Passphrase, null, NewPassphrase, Token);
        Assert.Null(_settings.Value);
        Assert.Equal(0, _remote.Requests);

        await _manager.EnableAsync("PC", "coffre", Password, Token);
        await _manager.SynchronizeAsync();
        _remote.IsReachable = false;
        await _manager.ChangeAsync(NewPassphrase, null, TestCryptoService.Passphrase, Token);
        _remote.IsReachable = true;
        await _manager.SynchronizeAsync();

        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
        Assert.Equal(_vault.GetStoredFile(), Assert.Single(_remote.Files).Value);
    }

    [Fact]
    public async Task A_passphrase_that_cannot_be_changed_keeps_the_synchronisation()
    {
        await EnableAsync();
        var settings = _settings.Value;

        await Assert.ThrowsAnyAsync<Exception>(() => _manager.ChangeAsync("wrong", null, NewPassphrase, Token));
        await _manager.SynchronizeAsync();

        Assert.Equal(settings, _settings.Value);
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
    }

    [Fact]
    public async Task A_changed_passphrase_is_never_reported_as_a_failure()
    {
        await EnableAsync();
        _settings.FailWrites = true;

        await _manager.ChangeAsync(TestCryptoService.Passphrase, null, NewPassphrase, Token);
        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.PasswordRequired, _manager.State);

        // The password that cannot be read does not prevent from changing the passphrase again
        _settings.FailWrites = false;
        await _manager.ChangeAsync(NewPassphrase, null, "a third test phrase", Token);
        await _manager.EnableAsync("PC", "coffre", Password, Token);
        await _manager.SynchronizeAsync();
        Assert.Equal(VaultSyncState.Synchronized, _manager.State);
    }

    [Fact]
    public async Task A_device_no_longer_used_is_removed_after_a_last_merge()
    {
        await EnableAsync();
        var phone = await AddPhoneAsync("Known", TestCryptoService.Passphrase);
        await _manager.SynchronizeAsync();
        var device = Assert.Single(_manager.Devices);
        // Written since the last exchange
        await phone.AddAsync(NewEntry("Last one"), Token);
        _remote.Files[PhoneFile] = phone.GetStoredFile();

        await _manager.RemoveDeviceAsync(device, Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(["Known", "Last one"], Labels(_vault));
        Assert.Empty(_manager.Devices);
        Assert.Equal([new(_manager.Settings!.FileName, _vault.GetStoredFile())], _remote.Files);
    }

    [Fact]
    public async Task A_file_that_became_unreadable_is_not_removed_without_the_agreement_of_the_user()
    {
        await EnableAsync();
        await AddPhoneAsync("Known", TestCryptoService.Passphrase);
        await _manager.SynchronizeAsync();
        var device = Assert.Single(_manager.Devices);
        await AddPhoneAsync("Not seen");

        var error = await Assert.ThrowsAsync<VaultException>(() => _manager.RemoveDeviceAsync(device, Token));
        Assert.Equal(VaultErrorCode.DecryptionFailed, error.Code);
        Assert.True(_remote.Files.ContainsKey(PhoneFile));

        await _manager.SynchronizeAsync();
        await _manager.RemoveDeviceAsync(Assert.Single(_manager.Devices), Token);
        Assert.False(_remote.Files.ContainsKey(PhoneFile));
    }

    [Fact]
    public async Task The_file_of_this_device_cannot_be_removed()
    {
        await EnableAsync();
        var own = new VaultSyncDevice(_manager.Settings!.FileName.ToUpperInvariant(), null, null);

        await Assert.ThrowsAsync<ArgumentException>(() => _manager.RemoveDeviceAsync(own, Token));

        Assert.Single(_remote.Files);
    }

    [Fact]
    public async Task Once_disabled_nothing_more_is_sent()
    {
        await EnableAsync();
        await _manager.DisableAsync(Token);
        var requests = _remote.Requests;

        await _vault.AddAsync(NewEntry(), Token);
        await _manager.SynchronizeAsync();

        Assert.Equal(requests, _remote.Requests);
        Assert.Null(_settings.Value);
        Assert.Equal(VaultSyncState.Disabled, _manager.State);
        Assert.Single(_remote.Files);
    }

    [Theory]
    [InlineData("PC bureau", "PC-bureau-")]
    [InlineData("Téléphone d'Été", "Telephone-d-Ete-")]
    [InlineData("  ../../é\\x  ", "e-x-")]
    [InlineData("🔑", "Appareil-")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-")]
    public void The_name_of_the_file_only_has_simple_characters_and_a_random_code(string deviceName, string start)
    {
        var fileName = VaultSyncSettings.CreateFileName(deviceName);

        Assert.Matches($"^{start}[0-9a-f]{{4}}\\.enc$", fileName);
        Assert.True(VaultSynchronizer.IsValidFileName(fileName));
    }

    [Fact]
    public async Task File_of_this_device_moves_from_the_main_folder_to_the_one_of_the_user()
    {
        await EnableAsync();
        var fileName = _manager.Settings!.FileName;
        // As left by the version without users; its file holds an entry that this vault lost with an old backup
        await _vault.AddAsync(NewEntry("Kept entry"), Token);
        var main = new SortedDictionary<string, string> { [fileName] = _vault.GetStoredFile(), ["Android-1a2b.enc"] = "file of a device not updated yet" };
        _remote.Folders[""] = main;
        var backup = TestCryptoService.Seal("""{"version":3,"entries":[],"deleted":[]}""");
        _remote.Files.Clear();
        await _vault.ImportAsync(backup, TestCryptoService.Passphrase, Token);
        await _manager.SynchronizeAsync();
        _remote.Files.Clear();
        _settings.Value = _settings.Value! with { FormerFolders = [""] };

        await _manager.SynchronizeAsync();
        await _manager.SynchronizeAsync();

        Assert.Equal(["Kept entry"], Labels(_vault));
        Assert.Equal(["Android-1a2b.enc"], main.Keys);
        Assert.Equal([new(fileName, _vault.GetStoredFile())], _remote.Files);
        Assert.Empty(_settings.Value!.FormerFolders!);
        Assert.Empty(_manager.Settings!.FormerFolders!);
    }

    [Fact]
    public async Task File_in_the_former_folder_is_kept_until_the_new_one_is_written()
    {
        await EnableAsync();
        var fileName = _manager.Settings!.FileName;
        _remote.Folders[""] = new() { [fileName] = _vault.GetStoredFile() };
        _settings.Value = _settings.Value! with { FormerFolders = [""] };
        _remote.IsReachable = false;

        await _manager.SynchronizeAsync();

        Assert.Equal([fileName], _remote.Folders[""].Keys);
        Assert.Equal([""], _settings.Value!.FormerFolders!);
    }

    [Fact]
    public async Task Users_of_a_browser_only_exchange_the_files_of_their_own_folder()
    {
        await EnableAsync();
        await _vault.AddAsync(NewEntry("First user"), Token);
        await _manager.SynchronizeAsync();
        var files = _remote.Files.ToList();
        _vault.Lock();
        var marc = VaultUser.Parse("Marc")!;
        await _vault.CreateAsync(marc, TestCryptoService.Passphrase, Token);
        await _vault.AddAsync(NewEntry("Second user"), Token);

        await _manager.EnableAsync("PC", "coffre", Password, Token);
        await _manager.SynchronizeAsync();

        Assert.Empty(_manager.Devices);
        Assert.Equal(["Second user"], Labels(_vault));
        Assert.Equal(files, _remote.Files);
        Assert.Equal([new(_manager.Settings!.FileName, _vault.GetStoredFile(marc))], _remote.Folders["marc"]);
    }

    [Fact]
    public async Task Exchange_stops_when_another_user_opens_a_vault()
    {
        // Same passphrase on purpose: the two test vaults then have the same key
        var marc = VaultUser.Parse("Marc")!;
        await _vault.CreateAsync(marc, TestCryptoService.Passphrase, Token);
        await _vault.AddAsync(NewEntry("Marc entry"), Token);
        _vault.Lock();
        await AddPhoneAsync("Phone entry", TestCryptoService.Passphrase);
        await EnableAsync();
        Assert.Single(_manager.Devices);
        await _vault.AddAsync(NewEntry("Own entry"), Token);
        await _manager.SynchronizeAsync();
        var files = _remote.Files.ToList();

        _remote.OnListed = () =>
        {
            _remote.OnListed = null;
            _vault.Lock();
            _vault.UnlockAsync(marc, TestCryptoService.Passphrase, Token).GetAwaiter().GetResult();
        };
        await _manager.SynchronizeAsync();
        await _manager.SynchronizeAsync();

        Assert.Equal(["Marc entry"], Labels(_vault));
        Assert.Equal(files, _remote.Files);
        Assert.Null(_manager.Settings);
        Assert.Empty(_manager.Devices);
        Assert.Null(_manager.LastSuccess);
        Assert.Equal(VaultSyncState.Disabled, _manager.State);

        _vault.Lock();
        await UnlockAsync();
        await _manager.SynchronizeAsync();
        Assert.NotNull(_manager.Settings);
        Assert.Equal(["Own entry", "Phone entry"], Labels(_vault));
    }

    /// <summary>
    /// Add the file of another device, whose vault has another passphrase by default.
    /// </summary>
    private async Task<VaultService> AddPhoneAsync(string label, string passphrase = NewPassphrase)
    {
        var phone = new VaultService(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions());
        await phone.UnlockAsync(passphrase, Token);
        await phone.AddAsync(NewEntry(label), Token);
        _remote.Files[PhoneFile] = phone.GetStoredFile();
        return phone;
    }

    private static IEnumerable<string> Labels(VaultService vault)
    {
        return vault.Search(null).Select(entry => entry.Label).Order(StringComparer.Ordinal);
    }

    private async Task EnableAsync()
    {
        await UnlockAsync();
        await _manager.EnableAsync("PC", "coffre", Password, Token);
        await _manager.SynchronizeAsync();
    }

    private async Task UnlockAsync()
    {
        await Task.Yield();
        await _vault.UnlockAsync(TestCryptoService.Passphrase, Token);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10, Token);
        }

        Assert.True(condition());
    }

    private static PasswordEntry NewEntry(string label = "Entry")
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = label, Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }

    private sealed class MemorySettingsStorage : IVaultSyncSettingsStorage
    {
        public Dictionary<VaultUser, VaultSyncSettings?> Values { get; } = [];

        public VaultSyncSettings? Value
        {
            get => Values.GetValueOrDefault(SingleUser.User);
            set => Values[SingleUser.User] = value;
        }

        public bool FailWrites { get; set; }

        public Task<VaultSyncSettings?> LoadSettingsAsync(VaultUser user, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Values.GetValueOrDefault(user));
        }

        public Task SaveSettingsAsync(VaultUser user, VaultSyncSettings? settings, CancellationToken cancellationToken = default)
        {
            if (FailWrites)
            {
                throw new VaultException(VaultErrorCode.StorageFailed);
            }

            Values[user] = settings;
            return Task.CompletedTask;
        }
    }
}

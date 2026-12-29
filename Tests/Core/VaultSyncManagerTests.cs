namespace Vault.Tests.Core;

public sealed class VaultSyncManagerTests
{
    private const string Password = "throwaway-account";
    private readonly MemoryVaultRemote _remote = new() { Password = Password };
    private readonly MemorySettingsStorage _settings = new();
    private readonly MemoryVaultStorage _storage = new();
    private readonly VaultService _vault;
    private readonly VaultSyncManager _manager;

    public VaultSyncManagerTests()
    {
        _vault = new VaultService(_storage, new TestCryptoService(), new VaultEncryptionOptions());
        _manager = new VaultSyncManager(_vault, new VaultSynchronizer(_vault, _remote), _remote, _settings, TimeProvider.System);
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

    private async Task EnableAsync()
    {
        await UnlockAsync();
        await _manager.EnableAsync("PC", "coffre", Password, Token);
        await _manager.SynchronizeAsync();
    }

    private Task UnlockAsync()
    {
        return _vault.UnlockAsync(TestCryptoService.Passphrase, Token);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10, Token);
        }

        Assert.True(condition());
    }

    private static PasswordEntry NewEntry()
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = "Entry", Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }

    private sealed class MemorySettingsStorage : IVaultSyncSettingsStorage
    {
        public VaultSyncSettings? Value { get; set; }

        public Task<VaultSyncSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Value);
        }

        public Task SaveSettingsAsync(VaultSyncSettings? settings, CancellationToken cancellationToken = default)
        {
            Value = settings;
            return Task.CompletedTask;
        }
    }
}

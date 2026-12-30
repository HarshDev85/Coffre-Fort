namespace Vault.Tests.Core;

public sealed class VaultBiometricsTests
{
    private const string Passphrase = TestCryptoService.Passphrase;
    private static readonly VaultUser _user = VaultUser.Parse("Alex")!;
    private readonly MemoryVaultStorage _vaultStorage = new();
    private readonly TestCryptoService _crypto = new();
    private readonly TestBiometrics _device;
    private readonly ManualClock _clock = new();
    private readonly VaultService _vault;
    private readonly VaultBiometrics _biometrics;

    public VaultBiometricsTests()
    {
        _device = new TestBiometrics(_crypto);
        _vault = new VaultService(_vaultStorage, _crypto, new VaultEncryptionOptions());
        _biometrics = new VaultBiometrics(_vault, _vaultStorage, _device, _device, new VaultBiometricsOptions(), _clock);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task<VaultBiometricsState> GetStateAsync()
    {
        return _biometrics.GetStateAsync(_user, Token);
    }

    private async Task EnableAsync()
    {
        await _vault.CreateAsync(_user, Passphrase, Token);
        await _biometrics.EnableAsync(Passphrase, Token);
    }

    [Fact]
    public async Task Biometrics_open_the_vault_without_the_passphrase()
    {
        await EnableAsync();
        await _vault.AddAsync(new PasswordEntry { Id = Guid.NewGuid(), Label = "Site", Password = "secret-value", CreatedAt = _clock.Now, UpdatedAt = _clock.Now }, Token);
        _vault.Lock();
        var uses = _crypto.PassphraseUses;

        Assert.Equal(VaultBiometricsState.Ready, await GetStateAsync());
        await _biometrics.UnlockAsync(_user, Token);

        Assert.Equal(_user, _vault.User);
        Assert.Equal("Site", Assert.Single(_vault.Search(null)).Label);
        Assert.Equal(uses, _crypto.PassphraseUses);
        // The vault can be stored again with the opened key
        await _vault.DeleteAsync(_vault.Search(null)[0].Id, Token);
    }

    [Fact]
    public async Task Biometrics_are_off_until_the_user_enables_them()
    {
        await _vault.CreateAsync(_user, Passphrase, Token);

        Assert.Equal(VaultBiometricsState.Disabled, await GetStateAsync());
        _vault.Lock();
        var error = await Assert.ThrowsAsync<VaultException>(() => _biometrics.UnlockAsync(_user, Token));
        Assert.Equal(VaultErrorCode.BiometricsUnavailable, error.Code);
        Assert.Equal(VaultErrorCode.Locked, (await Assert.ThrowsAsync<VaultException>(() => _biometrics.EnableAsync(Passphrase, Token))).Code);
    }

    [Fact]
    public async Task A_wrong_passphrase_enables_nothing()
    {
        await _vault.CreateAsync(_user, Passphrase, Token);

        var error = await Assert.ThrowsAsync<VaultException>(() => _biometrics.EnableAsync("another phrase", Token));

        Assert.Equal(VaultErrorCode.DecryptionFailed, error.Code);
        Assert.Empty(_device.Records);
    }

    [Fact]
    public async Task A_device_that_is_not_compatible_offers_nothing()
    {
        await EnableAsync();
        _device.IsAvailable = false;

        Assert.Equal(VaultBiometricsState.Unavailable, await GetStateAsync());
    }

    [Fact]
    public async Task A_cancelled_check_leaves_the_vault_locked()
    {
        await EnableAsync();
        _vault.Lock();
        _device.Refuses = true;

        var error = await Assert.ThrowsAsync<VaultException>(() => _biometrics.UnlockAsync(_user, Token));

        Assert.Equal(VaultErrorCode.BiometricsCancelled, error.Code);
        Assert.False(_vault.IsUnlocked);
        // The passphrase still opens it, and biometrics stay enabled
        await _vault.UnlockAsync(_user, Passphrase, Token);
        Assert.Equal(VaultBiometricsState.Ready, await GetStateAsync());
    }

    [Fact]
    public async Task The_passphrase_is_asked_again_after_the_delay()
    {
        await EnableAsync();
        _vault.Lock();
        _clock.Now += TimeSpan.FromDays(14) - TimeSpan.FromMinutes(1);
        Assert.Equal(VaultBiometricsState.Ready, await GetStateAsync());

        _clock.Now += TimeSpan.FromMinutes(1);

        Assert.Equal(VaultBiometricsState.PassphraseRequired, await GetStateAsync());
        await Assert.ThrowsAsync<VaultException>(() => _biometrics.UnlockAsync(_user, Token));
        Assert.False(_vault.IsUnlocked);

        await _biometrics.ConfirmPassphraseAsync(_user, Token);
        Assert.Equal(VaultBiometricsState.Ready, await GetStateAsync());
    }

    [Fact]
    public async Task Opening_with_biometrics_does_not_postpone_the_passphrase()
    {
        await EnableAsync();
        _vault.Lock();
        _clock.Now += TimeSpan.FromDays(10);
        await _biometrics.UnlockAsync(_user, Token);
        _clock.Now += TimeSpan.FromDays(4);

        Assert.Equal(VaultBiometricsState.PassphraseRequired, await GetStateAsync());
    }

    [Fact]
    public async Task A_clock_set_back_asks_for_the_passphrase()
    {
        await EnableAsync();
        _clock.Now -= TimeSpan.FromDays(1);

        Assert.Equal(VaultBiometricsState.PassphraseRequired, await GetStateAsync());
    }

    [Fact]
    public async Task The_passphrase_is_never_asked_again_without_delay()
    {
        await EnableAsync();
        var biometrics = new VaultBiometrics(_vault, _vaultStorage, _device, _device, new VaultBiometricsOptions { PassphraseInterval = TimeSpan.Zero }, _clock);
        _clock.Now += TimeSpan.FromDays(1000);

        Assert.Equal(VaultBiometricsState.Ready, await biometrics.GetStateAsync(_user, Token));
    }

    [Fact]
    public async Task A_new_passphrase_disables_biometrics()
    {
        await EnableAsync();
        await _vault.ChangeAsync(Passphrase, null, "a new passphrase", Token);

        Assert.Equal(VaultBiometricsState.Disabled, await GetStateAsync());
        Assert.Empty(_device.Records);
        Assert.Equal(1, _device.Released);
    }

    [Fact]
    public async Task Disabling_deletes_the_key_of_this_user_only()
    {
        await EnableAsync();
        var other = VaultUser.Parse("Sam")!;
        await _vault.CreateAsync(other, Passphrase, Token);
        await _biometrics.EnableAsync(Passphrase, Token);

        await _biometrics.DisableAsync(_user, Token);
        await _biometrics.DisableAsync(_user, Token);

        Assert.Equal(VaultBiometricsState.Disabled, await GetStateAsync());
        Assert.Equal(VaultBiometricsState.Ready, await _biometrics.GetStateAsync(other, Token));
        Assert.Equal(1, _device.Released);
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }

    /// <summary>
    /// A device whose passkey simply keeps the passphrase, and its storage.
    /// </summary>
    private sealed class TestBiometrics(TestCryptoService crypto) : IBiometricCrypto, IBiometricStorage
    {
        public Dictionary<VaultUser, BiometricRecord> Records { get; } = [];

        public bool IsAvailable { get; set; } = true;

        public bool Refuses { get; set; }

        public int Released { get; private set; }

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(IsAvailable);
        }

        public Task<BiometricKey> ProtectKeyAsync(string encryptedFileJson, string password, string userName, CancellationToken cancellationToken = default)
        {
            var key = new BiometricKey(userName, string.Empty, string.Empty, 0, string.Empty, password);
            return IsKeyOf(encryptedFileJson, key) ? Task.FromResult(key) : throw new VaultException(VaultErrorCode.DecryptionFailed);
        }

        public Task<OpenedVaultFile> OpenAsync(string encryptedFileJson, BiometricKey key, CancellationToken cancellationToken = default)
        {
            if (Refuses)
            {
                throw new VaultException(VaultErrorCode.BiometricsCancelled);
            }

            var keyHandle = Guid.NewGuid().ToString();
            crypto.Keys.Add(keyHandle, key.WrappedKey);
            return Task.FromResult(new OpenedVaultFile(keyHandle, TestCryptoService.Unseal(encryptedFileJson, key.WrappedKey)));
        }

        public bool IsKeyOf(string encryptedFileJson, BiometricKey key)
        {
            return encryptedFileJson.StartsWith(TestCryptoService.Seal(string.Empty, key.WrappedKey), StringComparison.Ordinal);
        }

        public Task ReleaseAsync(BiometricKey key, CancellationToken cancellationToken = default)
        {
            Released++;
            return Task.CompletedTask;
        }

        public Task<BiometricRecord?> LoadBiometricsAsync(VaultUser user, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Records.GetValueOrDefault(user));
        }

        public Task SaveBiometricsAsync(VaultUser user, BiometricRecord? record, CancellationToken cancellationToken = default)
        {
            if (record is null)
            {
                Records.Remove(user);
            }
            else
            {
                Records[user] = record;
            }

            return Task.CompletedTask;
        }
    }
}

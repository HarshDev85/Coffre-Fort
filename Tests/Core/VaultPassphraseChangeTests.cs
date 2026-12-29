namespace Vault.Tests.Core;

public sealed class VaultPassphraseChangeTests
{
    private const string NewPassphrase = "another test phrase";
    private readonly TestCryptoService _crypto = new();
    private readonly MemoryVaultStorage _storage = new();
    private readonly VaultService _vault;

    public VaultPassphraseChangeTests()
    {
        _vault = new VaultService(_storage, _crypto, new VaultEncryptionOptions());
    }

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_new_passphrase_opens_the_vault_and_the_entries_are_kept()
    {
        await CreateAsync();
        var content = TestCryptoService.Unseal(_vault.GetStoredFile());
        var saves = 0;
        _vault.Saved += () => saves++;

        await _vault.ChangePassphraseAsync(TestCryptoService.Passphrase, NewPassphrase, Token);

        Assert.True(_vault.IsUnlocked);
        Assert.Equal(1, saves);
        Assert.Equal(NewPassphrase, Assert.Single(_crypto.Keys).Value);
        Assert.Equal(content, TestCryptoService.Unseal((await _storage.LoadAsync(Token))!, NewPassphrase));
        await _vault.AddAsync(NewEntry("After"), Token);

        _vault.Lock();
        await Assert.ThrowsAnyAsync<Exception>(() => _vault.UnlockAsync(TestCryptoService.Passphrase, Token));
        await _vault.UnlockAsync(NewPassphrase, Token);
        Assert.Equal(2, _vault.Search(null).Count);
    }

    [Theory]
    [InlineData("wrong passphrase", NewPassphrase, false)]
    [InlineData(TestCryptoService.Passphrase, "short", false)]
    [InlineData(TestCryptoService.Passphrase, NewPassphrase, true)]
    public async Task A_change_that_fails_keeps_the_vault_and_its_passphrase(string current, string next, bool failWrites)
    {
        await CreateAsync();
        var storedFile = _vault.GetStoredFile();
        _storage.FailWrites = failWrites;

        await Assert.ThrowsAnyAsync<Exception>(() => _vault.ChangePassphraseAsync(current, next, Token));

        _storage.FailWrites = false;
        Assert.Equal(storedFile, await _storage.LoadAsync(Token));
        Assert.Equal(TestCryptoService.Passphrase, Assert.Single(_crypto.Keys).Value);
        await _vault.AddAsync(NewEntry("After"), Token);
    }

    [Fact]
    public async Task A_locked_vault_is_refused()
    {
        await CreateAsync();
        _vault.Lock();

        var error = await Assert.ThrowsAsync<VaultException>(() => _vault.ChangePassphraseAsync(TestCryptoService.Passphrase, NewPassphrase, Token));

        Assert.Equal(VaultErrorCode.Locked, error.Code);
        Assert.Empty(_crypto.Keys);
    }

    [Fact]
    public async Task A_vault_locked_before_it_is_stored_keeps_its_passphrase()
    {
        await CreateAsync();
        _crypto.OnEncrypted = _vault.Lock;

        await Assert.ThrowsAsync<VaultException>(() => _vault.ChangePassphraseAsync(TestCryptoService.Passphrase, NewPassphrase, Token));

        Assert.Empty(_crypto.Keys);
        await _vault.UnlockAsync(TestCryptoService.Passphrase, Token);
    }

    [Fact]
    public async Task A_vault_locked_once_stored_has_the_new_passphrase_and_no_error_is_reported()
    {
        await CreateAsync();
        _storage.OnReplaced = _vault.Lock;

        await _vault.ChangePassphraseAsync(TestCryptoService.Passphrase, NewPassphrase, Token);

        Assert.False(_vault.IsUnlocked);
        Assert.Empty(_crypto.Keys);
        await _vault.UnlockAsync(NewPassphrase, Token);
    }

    [Fact]
    public async Task A_change_made_in_another_tab_is_not_lost()
    {
        await CreateAsync();
        var otherTab = new VaultService(_storage, new TestCryptoService(), new VaultEncryptionOptions());
        await otherTab.UnlockAsync(TestCryptoService.Passphrase, Token);
        await otherTab.AddAsync(NewEntry("Other tab"), Token);

        var error = await Assert.ThrowsAsync<VaultException>(() => _vault.ChangePassphraseAsync(TestCryptoService.Passphrase, NewPassphrase, Token));

        Assert.Equal(VaultErrorCode.ModifiedElsewhere, error.Code);
        Assert.Equal(2, _vault.Search(null).Count);
        await _vault.ChangePassphraseAsync(TestCryptoService.Passphrase, NewPassphrase, Token);

        // The other tab still has the former key: it cannot write over the vault, and is locked
        await Assert.ThrowsAsync<VaultException>(() => otherTab.AddAsync(NewEntry("Too late"), Token));
        Assert.False(otherTab.IsUnlocked);
        Assert.Equal(_vault.GetStoredFile(), await _storage.LoadAsync(Token));
    }

    private async Task CreateAsync()
    {
        await _vault.UnlockAsync(TestCryptoService.Passphrase, Token);
        await _vault.AddAsync(NewEntry("Before"), Token);
    }

    private static PasswordEntry NewEntry(string label)
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = label, Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }
}

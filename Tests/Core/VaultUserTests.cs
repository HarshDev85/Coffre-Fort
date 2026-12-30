namespace Vault.Tests.Core;

public sealed class VaultUserTests
{
    private const string OtherPassphrase = "another master phrase";
    private static readonly VaultUser _elodie = VaultUser.Parse("Élodie")!;
    private static readonly VaultUser _marc = VaultUser.Parse("Marc")!;
    private readonly MemoryVaultStorage _storage = new();

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Élodie", "elodie")]
    [InlineData("  ELODIE ", "elodie")]
    [InlineData("Jean Paul", "jean-paul")]
    [InlineData("Marie-L.", "marie-l")]
    [InlineData("../sync", "sync")]
    public void Name_gives_a_simple_identifier(string name, string id)
    {
        var user = VaultUser.Parse(name)!;

        Assert.Equal(id, user.Id);
        Assert.Equal(name.Trim(), user.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("--__")]
    [InlineData("12345678901234567890123456789012345678901")]
    public void Name_without_letter_or_too_long_is_refused(string? name)
    {
        Assert.Null(VaultUser.Parse(name));
    }

    [Fact]
    public void Same_name_typed_differently_is_the_same_user()
    {
        Assert.Equal(_elodie, VaultUser.Parse("elodie"));
        Assert.NotEqual(_elodie, _marc);
    }

    [Fact]
    public async Task Each_user_has_its_own_vault()
    {
        var vault = NewVault();
        await vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        await vault.AddAsync(NewEntry("Elodie entry"), Token);
        vault.Lock();
        Assert.Null(vault.User);

        await vault.CreateAsync(_marc, OtherPassphrase, Token);
        Assert.Equal(_marc, vault.User);
        Assert.Empty(vault.Search(null));
        await vault.AddAsync(NewEntry("Marc entry"), Token);
        vault.Lock();

        await vault.UnlockAsync(VaultUser.Parse("elodie")!, TestCryptoService.Passphrase, Token);
        Assert.Equal("Elodie entry", Assert.Single(vault.Search(null)).Label);
        vault.Lock();
        await Assert.ThrowsAnyAsync<Exception>(() => vault.UnlockAsync(_marc, TestCryptoService.Passphrase, Token));
        Assert.False(vault.IsUnlocked);
    }

    [Fact]
    public async Task Unknown_user_never_gets_an_empty_vault_by_mistake()
    {
        var vault = NewVault();
        await vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        vault.Lock();

        var error = await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync(_marc, TestCryptoService.Passphrase, Token));

        Assert.Equal(VaultErrorCode.VaultNotFound, error.Code);
        Assert.Equal([_elodie], _storage.Files.Keys);
    }

    [Fact]
    public async Task Creation_never_replaces_the_vault_of_the_user()
    {
        var vault = NewVault();
        await vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        var stored = _storage.Files[_elodie];

        var error = await Assert.ThrowsAsync<VaultException>(() => NewVault().CreateAsync(_elodie, OtherPassphrase, Token));

        Assert.Equal(VaultErrorCode.ModifiedElsewhere, error.Code);
        Assert.Equal(stored, _storage.Files[_elodie]);
    }

    [Fact]
    public async Task Vault_without_user_is_given_to_the_user_who_opens_it()
    {
        var file = await NewFileAsync("Old entry");
        _storage.Unnamed = file;
        var vault = NewVault();

        await Assert.ThrowsAnyAsync<Exception>(() => vault.UnlockAsync(_elodie, OtherPassphrase, Token));
        Assert.Equal(file, _storage.Unnamed);
        Assert.Empty(_storage.Files);

        await vault.UnlockAsync(_elodie, TestCryptoService.Passphrase, Token);
        Assert.Null(_storage.Unnamed);
        Assert.Equal(file, _storage.Files[_elodie]);
        Assert.Equal("Old entry", Assert.Single(vault.Search(null)).Label);
        await vault.AddAsync(NewEntry("New entry"), Token);
    }

    [Fact]
    public async Task Vault_without_user_is_kept_when_it_cannot_be_given()
    {
        var file = await NewFileAsync("Old entry");
        _storage.Unnamed = file;
        _storage.FailWrites = true;
        var crypto = new TestCryptoService();
        var vault = NewVault(crypto);

        await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync(_elodie, TestCryptoService.Passphrase, Token));

        Assert.False(vault.IsUnlocked);
        Assert.Empty(crypto.Keys);
        Assert.Equal(file, _storage.Unnamed);
    }

    [Fact]
    public async Task User_with_a_vault_does_not_take_the_vault_without_user()
    {
        var vault = NewVault();
        await vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        vault.Lock();
        var file = await NewFileAsync("Old entry");
        _storage.Unnamed = file;

        await vault.UnlockAsync(_elodie, TestCryptoService.Passphrase, Token);

        Assert.Empty(vault.Search(null));
        Assert.Equal(file, _storage.Unnamed);
    }

    [Fact]
    public async Task Import_replaces_the_vault_without_user_only_when_the_user_has_none()
    {
        var (old, backup) = (await NewFileAsync("Old entry"), await NewFileAsync("Backup entry"));
        _storage.Unnamed = old;
        var vault = NewVault();

        await vault.ImportAsync(_elodie, backup, TestCryptoService.Passphrase, Token);
        Assert.Null(_storage.Unnamed);
        Assert.Equal(backup, _storage.Files[_elodie]);

        _storage.Unnamed = old;
        await vault.ImportAsync(_elodie, backup, TestCryptoService.Passphrase, Token);
        Assert.Equal(old, _storage.Unnamed);

        _storage.Unnamed = null;
        await vault.ImportAsync(_marc, backup, TestCryptoService.Passphrase, Token);
        Assert.Equal(_marc, vault.User);
        Assert.Equal(2, _storage.Files.Count);
    }

    [Fact]
    public async Task File_received_for_a_user_is_not_merged_into_the_vault_of_another_one()
    {
        // Same key on purpose: the vault of Marc comes from a backup of the one of Elodie
        var vault = NewVault();
        var file = await NewFileAsync("Elodie entry");
        await vault.CreateAsync(_marc, TestCryptoService.Passphrase, Token);

        var errors = new[]
        {
            await Assert.ThrowsAsync<VaultException>(() => vault.MergeAsync(_elodie, file, Token)),
            await Assert.ThrowsAsync<VaultException>(() => vault.MergeAndAdoptPassphraseAsync(_elodie, file, TestCryptoService.Passphrase, Token)),
            Assert.Throws<VaultException>(() => vault.GetStoredFile(_elodie))
        };

        Assert.All(errors, error => Assert.Equal(VaultErrorCode.Locked, error.Code));
        Assert.Empty(vault.Search(null));
    }

    [Fact]
    public async Task Save_in_progress_stays_in_the_vault_of_its_user()
    {
        var crypto = new TestCryptoService();
        var vault = NewVault(crypto);
        await vault.CreateAsync(_marc, TestCryptoService.Passphrase, Token);
        vault.Lock();
        await vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        var marcFile = _storage.Files[_marc];

        crypto.EncryptionDelay = TimeSpan.FromMilliseconds(50);
        var save = vault.AddAsync(NewEntry("Elodie entry"), Token);
        vault.Lock();
        await vault.UnlockAsync(_marc, TestCryptoService.Passphrase, Token);
        await save;

        Assert.Equal(_marc, vault.User);
        Assert.Equal(marcFile, _storage.Files[_marc]);
        Assert.Contains("Elodie entry", TestCryptoService.Unseal(_storage.Files[_elodie]), StringComparison.Ordinal);
    }

    private VaultService NewVault(TestCryptoService? crypto = null)
    {
        return new VaultService(_storage, crypto ?? new TestCryptoService(), new VaultEncryptionOptions());
    }

    private static async Task<string> NewFileAsync(string label)
    {
        var vault = new VaultService(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions());
        await vault.CreateAsync(_elodie, TestCryptoService.Passphrase, Token);
        await vault.AddAsync(NewEntry(label), Token);
        return vault.GetStoredFile(_elodie);
    }

    private static PasswordEntry NewEntry(string label)
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry { Id = Guid.NewGuid(), Label = label, Password = "secret-value", CreatedAt = now, UpdatedAt = now };
    }
}

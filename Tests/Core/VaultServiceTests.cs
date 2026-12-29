using System.Security.Cryptography;
using System.Text;

namespace Vault.Tests.Core;

public sealed class VaultServiceTests
{
    [Fact]
    public async Task Entries_are_persisted_through_crypto_and_restored_after_lock()
    {
        var storage = new MemoryVaultStorage();
        var crypto = new TestCryptoService();
        var vault = new VaultService(storage, crypto, new VaultEncryptionOptions());

        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        var now = DateTimeOffset.UtcNow;
        var entry = new PasswordEntry
        {
            Id = Guid.NewGuid(),
            Label = "Café",
            Username = "person@example.test",
            Password = "secret-value",
            Url = null,
            Description = null,
            CreatedAt = now,
            UpdatedAt = now
        };

        await vault.AddAsync(entry, Xunit.TestContext.Current.CancellationToken);
        Assert.StartsWith("test-envelope:", await storage.LoadAsync(Xunit.TestContext.Current.CancellationToken));
        Assert.Single(vault.Search("cafe"));

        vault.Lock();
        Assert.False(vault.IsUnlocked);
        Assert.Equal(VaultErrorCode.Locked, Assert.Throws<VaultException>(() => vault.Search("cafe")).Code);

        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        Assert.Equal("secret-value", Assert.Single(vault.Search("cafe")).Password);
    }

    [Fact]
    public async Task Invalid_decrypted_content_is_reported_with_a_stable_code()
    {
        var storage = new MemoryVaultStorage();
        var crypto = new TestCryptoService();
        await storage.SaveAsync(TestCryptoService.Seal("{ not json"), Xunit.TestContext.Current.CancellationToken);
        var vault = new VaultService(storage, crypto, new VaultEncryptionOptions());

        var exception = await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken));

        Assert.Equal(VaultErrorCode.InvalidContent, exception.Code);
        Assert.False(vault.IsUnlocked);
    }

    [Fact]
    public async Task Duplicate_identifiers_in_a_vault_are_rejected()
    {
        var storage = new MemoryVaultStorage();
        var crypto = new TestCryptoService();
        var id = Guid.NewGuid();
        var json = $$"""
            [
              { "id": "{{id}}", "label": "A", "password": "p", "createdAt": "2026-01-01T00:00:00Z", "updatedAt": "2026-01-01T00:00:00Z" },
              { "id": "{{id}}", "label": "B", "password": "p", "createdAt": "2026-01-01T00:00:00Z", "updatedAt": "2026-01-01T00:00:00Z" }
            ]
            """;
        await storage.SaveAsync(TestCryptoService.Seal(json), Xunit.TestContext.Current.CancellationToken);
        var vault = new VaultService(storage, crypto, new VaultEncryptionOptions());

        var exception = await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken));

        Assert.Equal(VaultErrorCode.InvalidContent, exception.Code);
    }

    [Fact]
    public async Task Updating_a_missing_entry_is_reported_with_a_stable_code()
    {
        var vault = new VaultService(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions());
        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        var now = DateTimeOffset.UtcNow;
        var entry = new PasswordEntry
        {
            Id = Guid.NewGuid(),
            Label = "Missing",
            Password = "secret-value",
            CreatedAt = now,
            UpdatedAt = now
        };

        var exception = await Assert.ThrowsAsync<VaultException>(() => vault.UpdateAsync(entry, Xunit.TestContext.Current.CancellationToken));

        Assert.Equal(VaultErrorCode.EntryNotFound, exception.Code);
    }

    [Fact]
    public async Task Creating_a_vault_with_a_short_passphrase_is_refused()
    {
        var storage = new MemoryVaultStorage();
        var vault = new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());

        var exception = await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync(new string('x', VaultPassphrasePolicy.MinimumLength - 1), Xunit.TestContext.Current.CancellationToken));

        Assert.Equal(VaultErrorCode.PassphraseTooShort, exception.Code);
        Assert.False(vault.IsUnlocked);
        Assert.Null(await storage.LoadAsync(Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_new_vault_is_stored_as_soon_as_it_is_created()
    {
        var storage = new MemoryVaultStorage();
        var vault = new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());

        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        vault.Lock();

        Assert.NotNull(await storage.LoadAsync(Xunit.TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<CryptographicException>(() => vault.UnlockAsync("another long phrase", Xunit.TestContext.Current.CancellationToken));
        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        Assert.Empty(vault.Search(null));
    }

    [Fact]
    public async Task Verifying_an_import_checks_the_passphrase_without_changing_the_vault()
    {
        var storage = new MemoryVaultStorage();
        var crypto = new TestCryptoService();
        var vault = new VaultService(storage, crypto, new VaultEncryptionOptions());
        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        var stored = await storage.LoadAsync(Xunit.TestContext.Current.CancellationToken);
        var json = """
            [{ "id": "8f2b3a52-1c1e-4d43-9f3e-3f1d1b3c9a10", "label": "A", "password": "p", "createdAt": "2026-01-01T00:00:00Z", "updatedAt": "2026-01-01T00:00:00Z" }]
            """;
        var backup = TestCryptoService.Seal(json);

        await Assert.ThrowsAsync<CryptographicException>(() => vault.VerifyImportAsync(backup, "wrong passphrase", Xunit.TestContext.Current.CancellationToken));
        Assert.Equal(1, await vault.VerifyImportAsync(backup, "test master phrase", Xunit.TestContext.Current.CancellationToken));

        Assert.Equal(stored, await storage.LoadAsync(Xunit.TestContext.Current.CancellationToken));
        Assert.Empty(vault.Search(null));
    }

    [Fact]
    public async Task A_change_made_in_another_tab_is_not_overwritten()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var crypto = new TestCryptoService();
        // Two tabs of the same browser share the same storage
        var firstTab = new VaultService(storage, crypto, new VaultEncryptionOptions());
        var secondTab = new VaultService(storage, crypto, new VaultEncryptionOptions());
        await firstTab.UnlockAsync("test master phrase", cancellationToken);
        await secondTab.UnlockAsync("test master phrase", cancellationToken);

        await firstTab.AddAsync(NewEntry("First tab"), cancellationToken);
        var error = await Assert.ThrowsAsync<VaultException>(() => secondTab.AddAsync(NewEntry("Second tab"), cancellationToken));

        Assert.Equal(VaultErrorCode.ModifiedElsewhere, error.Code);
        // Nothing written by the second tab, which now shows the stored vault
        Assert.Equal("First tab", Assert.Single(secondTab.Search(null)).Label);
        Assert.True(secondTab.IsUnlocked);

        // Done again, the change is stored next to the first one
        await secondTab.AddAsync(NewEntry("Second tab"), cancellationToken);
        var reopened = new VaultService(storage, crypto, new VaultEncryptionOptions());
        await reopened.UnlockAsync("test master phrase", cancellationToken);
        Assert.Equal(["First tab", "Second tab"], reopened.Search(null).Select(entry => entry.Label).Order());
    }

    [Fact]
    public async Task A_vault_replaced_with_another_passphrase_in_another_tab_is_locked()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var vault = new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());
        await vault.UnlockAsync("test master phrase", cancellationToken);
        // Another tab imported a backup protected by another passphrase
        await storage.SaveAsync("other-envelope", cancellationToken);

        var error = await Assert.ThrowsAsync<VaultException>(() => vault.AddAsync(NewEntry("Lost"), cancellationToken));

        Assert.Equal(VaultErrorCode.ModifiedElsewhere, error.Code);
        Assert.False(vault.IsUnlocked);
        Assert.Equal("other-envelope", await storage.LoadAsync(cancellationToken));
    }

    [Fact]
    public async Task An_updated_entry_is_stored_and_keeps_its_creation_date()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var vault = await OpenVaultAsync(storage);
        var entry = NewEntry("Before");
        await vault.AddAsync(entry, cancellationToken);
        var createdAt = vault.Find(entry.Id)!.CreatedAt;

        await vault.UpdateAsync(entry with { Label = "After", CreatedAt = createdAt.AddYears(-1) }, cancellationToken);

        var stored = Assert.Single((await OpenVaultAsync(storage)).Search(null));
        Assert.Equal("After", stored.Label);
        Assert.Equal(createdAt, stored.CreatedAt);
        Assert.True(stored.UpdatedAt >= createdAt);
    }

    [Fact]
    public async Task A_deleted_entry_is_removed_from_the_stored_vault()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var vault = await OpenVaultAsync(storage);
        var deleted = NewEntry("Deleted");
        await vault.AddAsync(deleted, cancellationToken);
        await vault.AddAsync(NewEntry("Kept"), cancellationToken);

        await vault.DeleteAsync(deleted.Id, cancellationToken);

        Assert.Null(vault.Find(deleted.Id));
        Assert.Equal("Kept", Assert.Single((await OpenVaultAsync(storage)).Search(null)).Label);
    }

    [Fact]
    public async Task An_import_replaces_the_stored_vault_and_unlocks_it()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var source = await OpenVaultAsync(new MemoryVaultStorage());
        await source.AddAsync(NewEntry("Imported"), cancellationToken);
        var backup = await source.ExportAsync(cancellationToken);
        var storage = new MemoryVaultStorage();
        var vault = await OpenVaultAsync(storage);
        await vault.AddAsync(NewEntry("Replaced"), cancellationToken);
        vault.Lock();

        await vault.ImportAsync(backup, Passphrase, cancellationToken);

        Assert.True(vault.IsUnlocked);
        Assert.Equal("Imported", Assert.Single(vault.Search(null)).Label);
        Assert.Equal(backup, await storage.LoadAsync(cancellationToken));
        // The imported file is the known one: the next save is not taken for a change made elsewhere
        await vault.AddAsync(NewEntry("Added"), cancellationToken);
        Assert.Equal(2, vault.Search(null).Count);
    }

    [Fact]
    public async Task An_import_with_a_wrong_passphrase_keeps_the_vault()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var vault = await OpenVaultAsync(storage);
        await vault.AddAsync(NewEntry("Kept"), cancellationToken);
        var stored = await storage.LoadAsync(cancellationToken);

        await Assert.ThrowsAsync<CryptographicException>(() => vault.ImportAsync(stored!, "wrong passphrase", cancellationToken));

        Assert.Equal("Kept", Assert.Single(vault.Search(null)).Label);
        Assert.Equal(stored, await storage.LoadAsync(cancellationToken));
    }

    [Theory]
    [InlineData("add")]
    [InlineData("update")]
    [InlineData("delete")]
    public async Task A_change_that_cannot_be_stored_is_undone(string change)
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var vault = await OpenVaultAsync(storage);
        var entry = NewEntry("Original");
        await vault.AddAsync(entry, cancellationToken);
        var before = vault.Search(null);
        var stored = await storage.LoadAsync(cancellationToken);
        storage.FailWrites = true;

        var error = await Assert.ThrowsAsync<VaultException>(() => change switch
        {
            "add" => vault.AddAsync(NewEntry("Added"), cancellationToken),
            "update" => vault.UpdateAsync(entry with { Label = "Changed" }, cancellationToken),
            _ => vault.DeleteAsync(entry.Id, cancellationToken)
        });

        Assert.Equal(VaultErrorCode.StorageFailed, error.Code);
        Assert.Equal(before, vault.Search(null));
        Assert.Equal(stored, await storage.LoadAsync(cancellationToken));
    }

    [Fact]
    public async Task An_entry_with_an_existing_identifier_is_refused()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var vault = await OpenVaultAsync(new MemoryVaultStorage());
        var entry = NewEntry("First");
        await vault.AddAsync(entry, cancellationToken);

        var error = await Assert.ThrowsAsync<VaultException>(() => vault.AddAsync(entry with { Label = "Second" }, cancellationToken));

        Assert.Equal(VaultErrorCode.DuplicateEntry, error.Code);
        Assert.Equal("First", Assert.Single(vault.Search(null)).Label);
    }

    [Fact]
    public async Task The_passphrase_is_only_used_to_open_the_vault()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var crypto = new TestCryptoService();
        var vault = new VaultService(new MemoryVaultStorage(), crypto, new VaultEncryptionOptions());

        await vault.UnlockAsync(Passphrase, cancellationToken);
        var entry = NewEntry("Entry");
        await vault.AddAsync(entry, cancellationToken);
        await vault.UpdateAsync(entry with { Label = "Changed" }, cancellationToken);
        await vault.ExportAsync(cancellationToken);
        await vault.DeleteAsync(entry.Id, cancellationToken);

        Assert.Equal(1, crypto.PassphraseUses);
        Assert.Single(crypto.Keys);
    }

    [Fact]
    public async Task Locking_the_vault_releases_its_key()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var crypto = new TestCryptoService();
        var vault = new VaultService(new MemoryVaultStorage(), crypto, new VaultEncryptionOptions());
        await vault.UnlockAsync(Passphrase, cancellationToken);

        vault.Lock();
        Assert.Empty(crypto.Keys);

        await vault.UnlockAsync(Passphrase, cancellationToken);
        Assert.Single(crypto.Keys);
    }

    [Fact]
    public async Task Imports_only_keep_the_key_of_the_open_vault()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var crypto = new TestCryptoService();
        var vault = new VaultService(new MemoryVaultStorage(), crypto, new VaultEncryptionOptions());
        await vault.UnlockAsync(Passphrase, cancellationToken);
        var firstKey = Assert.Single(crypto.Keys).Key;

        await vault.VerifyImportAsync(TestCryptoService.Seal("[]"), Passphrase, cancellationToken);
        await Assert.ThrowsAsync<VaultException>(() => vault.ImportAsync(TestCryptoService.Seal("{ not json"), Passphrase, cancellationToken));
        Assert.Equal(firstKey, Assert.Single(crypto.Keys).Key);

        await vault.ImportAsync(TestCryptoService.Seal("[]"), Passphrase, cancellationToken);
        Assert.NotEqual(firstKey, Assert.Single(crypto.Keys).Key);
        await vault.AddAsync(NewEntry("After import"), cancellationToken);
    }

    [Fact]
    public async Task A_vault_that_cannot_be_created_keeps_no_key()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var crypto = new TestCryptoService();
        var vault = new VaultService(new MemoryVaultStorage { FailWrites = true }, crypto, new VaultEncryptionOptions());

        await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync(Passphrase, cancellationToken));

        Assert.False(vault.IsUnlocked);
        Assert.Empty(crypto.Keys);
    }

    [Theory]
    [InlineData(VaultEncryptionDefaults.MinimumIterations - 1, false)]
    [InlineData(VaultEncryptionDefaults.MinimumIterations, true)]
    [InlineData(VaultEncryptionDefaults.MaximumIterations, true)]
    [InlineData(VaultEncryptionDefaults.MaximumIterations + 1, false)]
    public void The_number_of_iterations_is_bounded(int iterations, bool accepted)
    {
        var error = Record.Exception(() =>
            new VaultService(new MemoryVaultStorage(), new TestCryptoService(), new VaultEncryptionOptions { Iterations = iterations }));

        if (accepted)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.IsType<ArgumentOutOfRangeException>(error);
        }
    }

    private const string Passphrase = "test master phrase";

    private static async Task<VaultService> OpenVaultAsync(MemoryVaultStorage storage)
    {
        var vault = new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());
        await vault.UnlockAsync(Passphrase, Xunit.TestContext.Current.CancellationToken);
        return vault;
    }

    private static PasswordEntry NewEntry(string label)
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry
        {
            Id = Guid.NewGuid(),
            Label = label,
            Password = "secret-value",
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private sealed class MemoryVaultStorage : IVaultStorage
    {
        private string? _value;

        public bool FailWrites { get; set; }

        public Task<string?> LoadAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_value);
        }

        public Task SaveAsync(string encryptedFileJson, CancellationToken cancellationToken = default)
        {
            _value = encryptedFileJson;
            return Task.CompletedTask;
        }

        public Task<bool> ReplaceAsync(string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
        {
            if (FailWrites)
            {
                throw new VaultException(VaultErrorCode.StorageFailed);
            }

            if (_value != expectedFileJson)
            {
                return Task.FromResult(false);
            }

            _value = encryptedFileJson;
            return Task.FromResult(true);
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            _value = null;
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Readable "encryption" that follows the key handles: an operation with a released key fails.
    /// </summary>
    private sealed class TestCryptoService : ICryptoService
    {
        private const string Prefix = "test-envelope:";

        public Dictionary<string, string> Keys { get; } = [];

        public int PassphraseUses { get; private set; }

        public static string Seal(string plaintextJson)
        {
            return Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintextJson));
        }

        public Task<string> CreateKeyAsync(string password, int iterations, CancellationToken cancellationToken = default)
        {
            PassphraseUses++;
            return Task.FromResult(KeepKey(password));
        }

        public Task<OpenedVaultFile> OpenAsync(string encryptedFileJson, string password, int iterations, CancellationToken cancellationToken = default)
        {
            PassphraseUses++;
            var plaintext = Unseal(encryptedFileJson, password);
            return Task.FromResult(new OpenedVaultFile(KeepKey(password), plaintext));
        }

        public Task<string> EncryptAsync(string keyHandle, string plaintextJson, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
        {
            Assert.True(Keys.ContainsKey(keyHandle));
            return Task.FromResult(Seal(plaintextJson));
        }

        public Task<string> DecryptAsync(string keyHandle, string encryptedFileJson, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Unseal(encryptedFileJson, Keys[keyHandle]));
        }

        public void ForgetKey(string keyHandle)
        {
            Keys.Remove(keyHandle);
        }

        private string KeepKey(string password)
        {
            var keyHandle = Guid.NewGuid().ToString();
            Keys.Add(keyHandle, password);
            return keyHandle;
        }

        private static string Unseal(string encryptedFileJson, string password)
        {
            if (password != Passphrase || !encryptedFileJson.StartsWith(Prefix, StringComparison.Ordinal))
            {
                throw new CryptographicException("Invalid test envelope.");
            }

            return Encoding.UTF8.GetString(Convert.FromBase64String(encryptedFileJson[Prefix.Length..]));
        }
    }
}

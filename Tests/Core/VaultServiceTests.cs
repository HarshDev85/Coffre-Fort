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
        await storage.SaveAsync(await crypto.EncryptAsync("{ not json", "test master phrase", DateTimeOffset.UtcNow), Xunit.TestContext.Current.CancellationToken);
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
        await storage.SaveAsync(await crypto.EncryptAsync(json, "test master phrase", DateTimeOffset.UtcNow), Xunit.TestContext.Current.CancellationToken);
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
        var backup = await crypto.EncryptAsync(json, "test master phrase", DateTimeOffset.UtcNow);

        await Assert.ThrowsAsync<CryptographicException>(() => vault.VerifyImportAsync(backup, "wrong passphrase", Xunit.TestContext.Current.CancellationToken));
        Assert.Equal(1, await vault.VerifyImportAsync(backup, "test master phrase", Xunit.TestContext.Current.CancellationToken));

        Assert.Equal(stored, await storage.LoadAsync(Xunit.TestContext.Current.CancellationToken));
        Assert.Empty(vault.Search(null));
    }

    private sealed class MemoryVaultStorage : IVaultStorage
    {
        private string? _value;

        public Task<string?> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(_value);

        public Task SaveAsync(string encryptedFileJson, CancellationToken cancellationToken = default)
        {
            _value = encryptedFileJson;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            _value = null;
            return Task.CompletedTask;
        }
    }

    private sealed class TestCryptoService : ICryptoService
    {
        public Task<string> EncryptAsync(
            string plaintextJson,
            string password,
            DateTimeOffset updatedAt,
            int iterations = VaultEncryptionDefaults.DefaultIterations,
            CancellationToken cancellationToken = default)
        {
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintextJson));
            return Task.FromResult($"test-envelope:{encoded}");
        }

        public Task<string> DecryptAsync(
            string encryptedFileJson,
            string password,
            CancellationToken cancellationToken = default)
        {
            if (password != "test master phrase" || !encryptedFileJson.StartsWith("test-envelope:", StringComparison.Ordinal))
            {
                throw new CryptographicException("Invalid test envelope.");
            }

            var encoded = encryptedFileJson["test-envelope:".Length..];
            return Task.FromResult(Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
        }
    }
}
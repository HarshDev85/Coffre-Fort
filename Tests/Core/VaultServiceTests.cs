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
        Assert.Throws<InvalidOperationException>(() => vault.Search("cafe"));

        await vault.UnlockAsync("test master phrase", Xunit.TestContext.Current.CancellationToken);
        Assert.Equal("secret-value", Assert.Single(vault.Search("cafe")).Password);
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
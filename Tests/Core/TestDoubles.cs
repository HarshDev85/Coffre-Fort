using System.Security.Cryptography;
using System.Text;

namespace Vault.Tests.Core;

/// <summary>
/// Storage in memory, shared by the vaults that use the same instance (as the tabs of a browser).
/// </summary>
internal sealed class MemoryVaultStorage : IVaultStorage
{
    private string? _value;

    public bool FailWrites { get; set; }

    public Action? OnReplaced { get; set; }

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
        OnReplaced?.Invoke();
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
internal sealed class TestCryptoService : ICryptoService
{
    public const string Passphrase = "test master phrase";

    private const string Prefix = "test-envelope:";

    public Dictionary<string, string> Keys { get; } = [];

    public Action? OnEncrypted { get; set; }

    public TimeSpan EncryptionDelay { get; set; }

    public int PassphraseUses { get; private set; }

    public static string Seal(string plaintextJson, string password = Passphrase)
    {
        return $"{Prefix}{password}:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintextJson));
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

    public async Task<string> EncryptAsync(string keyHandle, string plaintextJson, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
    {
        var password = Keys[keyHandle];
        OnEncrypted?.Invoke();
        await Task.Delay(EncryptionDelay, cancellationToken);
        return Seal(plaintextJson, password);
    }

    public Task<string> DecryptAsync(string keyHandle, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        try
        {
            return Task.FromResult(Unseal(encryptedFileJson, Keys[keyHandle]));
        }
        catch (CryptographicException ex)
        {
            throw new VaultException(VaultErrorCode.DecryptionFailed, ex);
        }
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

    public static string Unseal(string encryptedFileJson, string password = Passphrase)
    {
        var prefix = $"{Prefix}{password}:";
        if (!encryptedFileJson.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new CryptographicException("Invalid test envelope.");
        }

        return Encoding.UTF8.GetString(Convert.FromBase64String(encryptedFileJson[prefix.Length..]));
    }
}

/// <summary>
/// Remote folder in memory, shared by the devices of a test.
/// </summary>
internal sealed class MemoryVaultRemote : IVaultRemote
{
    public SortedDictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    public List<string> Writes { get; } = [];

    public bool IsReachable { get; set; } = true;

    public Action? OnListed { get; set; }

    /// <summary>The only accepted password; any one when it is <c>null</c>.</summary>
    public string? Password { get; set; }

    public int Requests { get; private set; }

    public Task<IReadOnlyList<string>> ListAsync(VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        OnListed?.Invoke();
        return Task.FromResult<IReadOnlyList<string>>([.. Files.Keys]);
    }

    public Task<string?> ReadAsync(string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        return Task.FromResult(Files.GetValueOrDefault(fileName));
    }

    public Task WriteAsync(string fileName, string encryptedFileJson, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        Files[fileName] = encryptedFileJson;
        Writes.Add(fileName);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        Files.Remove(fileName);
        return Task.CompletedTask;
    }

    private void Answer(VaultRemoteCredentials credentials)
    {
        Requests++;
        if (!IsReachable)
        {
            throw new VaultException(VaultErrorCode.RemoteUnreachable);
        }

        if (Password is not null && credentials.Password != Password)
        {
            throw new VaultException(VaultErrorCode.RemoteUnauthorized);
        }
    }
}

using System.Security.Cryptography;
using System.Text;

namespace Vault.Tests.Core;

/// <summary>
/// Storage in memory, shared by the vaults that use the same instance (as the tabs of a browser).
/// </summary>
internal sealed class MemoryVaultStorage : IVaultStorage
{
    public Dictionary<VaultUser, string> Files { get; } = [];

    /// <summary>The vault stored before the application had users.</summary>
    public string? Unnamed { get; set; }

    public bool FailWrites { get; set; }

    public Action? OnReplaced { get; set; }

    public Task<string?> LoadAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Files.GetValueOrDefault(user));
    }

    public Task SaveAsync(VaultUser user, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        Files[user] = encryptedFileJson;
        return Task.CompletedTask;
    }

    public Task<bool> ReplaceAsync(VaultUser user, string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        CheckWrites();
        if (Files.GetValueOrDefault(user) != expectedFileJson)
        {
            return Task.FromResult(false);
        }

        Files[user] = encryptedFileJson;
        OnReplaced?.Invoke();
        return Task.FromResult(true);
    }

    public Task<string?> LoadUnnamedAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Unnamed);
    }

    public Task<bool> AssignUnnamedAsync(VaultUser user, string expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        CheckWrites();
        if (Unnamed != expectedFileJson || !Files.TryAdd(user, encryptedFileJson))
        {
            return Task.FromResult(false);
        }

        Unnamed = null;
        return Task.FromResult(true);
    }

    /// <summary>Moves the synchronisation settings, in the same transaction in the browser.</summary>
    public Action<VaultUser, VaultUser>? OnRenamed { get; set; }

    public Task<bool> RenameAsync(VaultUser user, VaultUser newUser, string expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        CheckWrites();
        if (Files.GetValueOrDefault(user) != expectedFileJson || (newUser != user && Files.ContainsKey(newUser)))
        {
            return Task.FromResult(false);
        }

        Files.Remove(user);
        Files[newUser] = encryptedFileJson;
        OnRenamed?.Invoke(user, newUser);
        return Task.FromResult(true);
    }

    private void CheckWrites()
    {
        if (FailWrites)
        {
            throw new VaultException(VaultErrorCode.StorageFailed);
        }
    }
}

/// <summary>
/// Shortcuts for the tests that only need one user.
/// </summary>
internal static class SingleUser
{
    public static VaultUser User { get; } = VaultUser.Parse("Test")!;

    public static Task<string?> LoadAsync(this MemoryVaultStorage storage, CancellationToken cancellationToken = default)
    {
        return storage.LoadAsync(User, cancellationToken);
    }

    public static Task SaveAsync(this MemoryVaultStorage storage, string file, CancellationToken cancellationToken = default)
    {
        return storage.SaveAsync(User, file, cancellationToken);
    }

    /// <summary>
    /// Unlock the vault, or create it when there is none.
    /// </summary>
    public static async Task UnlockAsync(this VaultService vault, string password, CancellationToken cancellationToken = default)
    {
        try
        {
            await vault.UnlockAsync(User, password, cancellationToken);
        }
        catch (VaultException ex) when (ex.Code == VaultErrorCode.VaultNotFound)
        {
            await vault.CreateAsync(User, password, cancellationToken);
        }
    }

    public static Task ImportAsync(this VaultService vault, string file, string password, CancellationToken cancellationToken = default)
    {
        return vault.ImportAsync(User, file, password, cancellationToken);
    }

    public static Task<bool> MergeAsync(this VaultService vault, string file, CancellationToken cancellationToken = default)
    {
        return vault.MergeAsync(User, file, cancellationToken);
    }

    public static string GetStoredFile(this VaultService vault)
    {
        return vault.GetStoredFile(User);
    }

    public static Task<IReadOnlyList<VaultSyncDevice>> SynchronizeAsync(this VaultSynchronizer synchronizer, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        return synchronizer.SynchronizeAsync(User, fileName, credentials, cancellationToken);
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
    /// <summary>The files of the user of most tests, by name.</summary>
    public SortedDictionary<string, string> Files => GetFolder(SingleUser.User.Id);

    public Dictionary<string, SortedDictionary<string, string>> Folders { get; } = [];

    public List<string> Writes { get; } = [];

    public bool IsReachable { get; set; } = true;

    public Action? OnListed { get; set; }

    /// <summary>The only accepted password; any one when it is <c>null</c>.</summary>
    public string? Password { get; set; }

    public int Requests { get; private set; }

    public Task<IReadOnlyList<string>> ListAsync(string folder, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        OnListed?.Invoke();
        return Task.FromResult<IReadOnlyList<string>>([.. GetFolder(folder).Keys]);
    }

    public Task<string?> ReadAsync(string folder, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        return Task.FromResult(GetFolder(folder).GetValueOrDefault(fileName));
    }

    public Task WriteAsync(string folder, string fileName, string encryptedFileJson, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        GetFolder(folder)[fileName] = encryptedFileJson;
        Writes.Add(fileName);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string folder, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        GetFolder(folder).Remove(fileName);
        return Task.CompletedTask;
    }

    public Task DeleteEmptyFolderAsync(string folder, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        Answer(credentials);
        if (GetFolder(folder).Count == 0)
        {
            Folders.Remove(folder);
        }

        return Task.CompletedTask;
    }

    private SortedDictionary<string, string> GetFolder(string folder)
    {
        if (!Folders.TryGetValue(folder, out var files))
        {
            Folders[folder] = files = new(StringComparer.Ordinal);
        }

        return files;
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

/// <summary>
/// Runs the code of a test one step at a time, as the single thread of a browser: the synchronisation, which works in the
/// background, relies on it.
/// </summary>
internal sealed class BrowserContext : SynchronizationContext
{
    private readonly Lock _lock = new();
    private Task _last = Task.CompletedTask;

    /// <summary>
    /// Use a new context for the current test; its code runs in it from the first <see cref="Task.Yield"/>.
    /// </summary>
    public static void Use()
    {
        SetSynchronizationContext(new BrowserContext());
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_lock)
        {
            _last = _last.ContinueWith(_ => Run(d, state), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void Run(SendOrPostCallback callback, object? state)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            callback(state);
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}

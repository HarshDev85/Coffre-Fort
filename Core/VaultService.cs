using System.Text.Json;

namespace Vault.Core;

public sealed class VaultService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IVaultStorage _storage;
    private readonly ICryptoService _crypto;
    private readonly int _iterations;
    private List<PasswordEntry>? _entries;
    private string? _masterPassword;
    // The stored vault as this instance last read or wrote it: a save is refused when the storage holds another one
    private string? _storedFile;

    public VaultService(IVaultStorage storage, ICryptoService crypto, VaultEncryptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(crypto);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Iterations < VaultEncryptionDefaults.MinimumIterations ||
            options.Iterations > VaultEncryptionDefaults.MaximumIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        _storage = storage;
        _crypto = crypto;
        _iterations = options.Iterations;
    }

    /// <summary>
    /// Raised when the vault is unlocked or locked, so that every view follows the same state.
    /// </summary>
    public event Action? StateChanged;

    public bool IsUnlocked => _entries is not null && _masterPassword is not null;

    public IReadOnlyList<PasswordEntry> Search(string? query)
    {
        EnsureUnlocked();
        return PasswordEntrySearch.Filter(_entries!, query);
    }

    public PasswordEntry? Find(Guid id)
    {
        EnsureUnlocked();
        return _entries!.FirstOrDefault(entry => entry.Id == id);
    }

    public async Task UnlockAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var encryptedFile = await _storage.LoadAsync(cancellationToken);
        if (encryptedFile is null)
        {
            // No vault yet: create and store it now, so that the confirmed passphrase is the one kept
            // (an empty vault used to be stored only with its first entry: any passphrase "created" it again).
            if (!VaultPassphrasePolicy.IsLongEnough(password))
            {
                throw new VaultException(VaultErrorCode.PassphraseTooShort);
            }

            _entries = [];
            _masterPassword = password;
            try
            {
                await SaveAsync(cancellationToken);
            }
            catch
            {
                _entries = null;
                _masterPassword = null;
                throw;
            }

            StateChanged?.Invoke();
            return;
        }

        var plaintext = await _crypto.DecryptAsync(encryptedFile, password, cancellationToken);
        var entries = DeserializeEntries(plaintext);
        _entries = entries;
        _masterPassword = password;
        _storedFile = encryptedFile;
        StateChanged?.Invoke();
    }

    public async Task AddAsync(PasswordEntry entry, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        var entries = _entries!;
        ValidateEntry(entry);
        if (entries.Any(existing => existing.Id == entry.Id))
        {
            throw new VaultException(VaultErrorCode.DuplicateEntry);
        }

        var now = DateTimeOffset.UtcNow;
        var storedEntry = entry with { CreatedAt = now, UpdatedAt = now };
        entries.Add(storedEntry);
        await SaveChangesAsync(() => entries.Remove(storedEntry), cancellationToken);
    }

    public async Task UpdateAsync(PasswordEntry entry, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        ValidateEntry(entry);
        var index = _entries!.FindIndex(existing => existing.Id == entry.Id);
        if (index < 0)
        {
            throw new VaultException(VaultErrorCode.EntryNotFound);
        }

        var entries = _entries;
        var previousEntry = entries[index];
        entries[index] = entry with
        {
            CreatedAt = previousEntry.CreatedAt,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await SaveChangesAsync(() => entries[index] = previousEntry, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        var entries = _entries!;
        var previousEntries = entries.ToList();
        entries.RemoveAll(entry => entry.Id == id);
        await SaveChangesAsync(() => _entries = previousEntries, cancellationToken);
    }

    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        await SaveChangesAsync(() => { }, cancellationToken);
        return _storedFile!;
    }

    /// <summary>
    /// Check that a backup file can be imported with a passphrase, without changing anything.
    /// </summary>
    /// <remarks>
    /// Used before asking to confirm the replacement of the stored vault: a wrong passphrase or an invalid
    /// file is reported at once (<see cref="VaultErrorCode.DecryptionFailed"/>, <see cref="VaultErrorCode.InvalidContent"/>...).
    /// </remarks>
    /// <param name="encryptedFileJson">The content of the backup file.</param>
    /// <param name="password">The passphrase of the backup file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of entries of the backup.</returns>
    public async Task<int> VerifyImportAsync(string encryptedFileJson, string password, CancellationToken cancellationToken = default)
    {
        var entries = await ReadBackupAsync(encryptedFileJson, password, cancellationToken);
        return entries.Count;
    }

    /// <summary>
    /// Replace the stored vault by a backup file; the passphrase of the file becomes the passphrase of the vault.
    /// </summary>
    /// <param name="encryptedFileJson">The content of the backup file.</param>
    /// <param name="password">The passphrase of the backup file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task ImportAsync(string encryptedFileJson, string password, CancellationToken cancellationToken = default)
    {
        var entries = await ReadBackupAsync(encryptedFileJson, password, cancellationToken);

        await _storage.SaveAsync(encryptedFileJson, cancellationToken);
        _entries = entries;
        _masterPassword = password;
        _storedFile = encryptedFileJson;
        StateChanged?.Invoke();
    }

    public void Lock()
    {
        _entries = null;
        _masterPassword = null;
        _storedFile = null;
        StateChanged?.Invoke();
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        EnsureUnlocked();
        var plaintext = JsonSerializer.Serialize(_entries, JsonOptions);
        var encryptedFile = await _crypto.EncryptAsync(
            plaintext,
            _masterPassword!,
            DateTimeOffset.UtcNow,
            _iterations,
            cancellationToken);
        if (!await _storage.ReplaceAsync(_storedFile, encryptedFile, cancellationToken))
        {
            throw new VaultException(VaultErrorCode.ModifiedElsewhere);
        }

        _storedFile = encryptedFile;
    }

    /// <summary>
    /// Store the entries changed in memory; on failure the change is undone, except when the vault was changed
    /// elsewhere: the stored vault is then reloaded instead (see <see cref="VaultErrorCode.ModifiedElsewhere"/>).
    /// </summary>
    /// <param name="rollback">Undo the change made in memory.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    private async Task SaveChangesAsync(Action rollback, CancellationToken cancellationToken)
    {
        try
        {
            await SaveAsync(cancellationToken);
        }
        catch (VaultException ex) when (ex.Code == VaultErrorCode.ModifiedElsewhere)
        {
            await ReloadAsync(cancellationToken);
            throw;
        }
        catch
        {
            rollback();
            throw;
        }
    }

    /// <summary>
    /// Read again the stored vault with the current passphrase; lock the vault when it is gone or can no longer be
    /// opened with it (replaced by an import with another passphrase).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var storedFile = await _storage.LoadAsync(cancellationToken);
            if (storedFile is not null)
            {
                var plaintext = await _crypto.DecryptAsync(storedFile, _masterPassword!, cancellationToken);
                _entries = DeserializeEntries(plaintext);
                _storedFile = storedFile;
                StateChanged?.Invoke();
                return;
            }
        }
        catch (Exception)
        {
            // The vault cannot be read again: it is locked below
        }

        Lock();
    }

    private async Task<List<PasswordEntry>> ReadBackupAsync(string encryptedFileJson, string password, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);

        var plaintext = await _crypto.DecryptAsync(encryptedFileJson, password, cancellationToken);
        return DeserializeEntries(plaintext);
    }

    private void EnsureUnlocked()
    {
        if (!IsUnlocked)
        {
            throw new VaultException(VaultErrorCode.Locked);
        }
    }

    private static List<PasswordEntry> DeserializeEntries(string plaintext)
    {
        List<PasswordEntry>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<PasswordEntry>>(plaintext, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new VaultException(VaultErrorCode.InvalidContent, ex);
        }

        if (entries is null)
        {
            throw new VaultException(VaultErrorCode.InvalidContent);
        }

        var ids = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            if (entry is null || !IsValidEntry(entry) || !ids.Add(entry.Id))
            {
                throw new VaultException(VaultErrorCode.InvalidContent);
            }
        }

        return entries;
    }

    private static void ValidateEntry(PasswordEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!IsValidEntry(entry))
        {
            throw new VaultException(VaultErrorCode.InvalidEntry);
        }
    }

    private static bool IsValidEntry(PasswordEntry entry) =>
        !string.IsNullOrWhiteSpace(entry.Label) &&
        !string.IsNullOrWhiteSpace(entry.Password) &&
        entry.Id != Guid.Empty &&
        entry.CreatedAt.Offset == TimeSpan.Zero &&
        entry.UpdatedAt.Offset == TimeSpan.Zero;
}
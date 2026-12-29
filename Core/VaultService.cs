using System.Text.Json;

namespace Vault.Core;

/// <summary>
/// The vault: unlocking, entries and backups. Decrypted entries are only kept in memory, until <see cref="Lock"/>.
/// </summary>
/// <remarks>
/// The passphrase is never kept: it gives a key, held by the encryption service and released when the vault is locked.
/// </remarks>
public sealed class VaultService
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IVaultStorage _storage;
    private readonly ICryptoService _crypto;
    private readonly int _iterations;
    private List<PasswordEntry>? _entries;
    // Handle of the key of the open vault, held by the encryption service
    private string? _keyHandle;
    // The stored vault as this instance last read or wrote it: a save is refused when the storage holds another one
    private string? _storedFile;

    /// <summary>
    /// Initializes a new instance of the <see cref="VaultService"/> class.
    /// </summary>
    /// <param name="storage">The storage of the encrypted vault.</param>
    /// <param name="crypto">The encryption service.</param>
    /// <param name="options">The encryption settings.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number of iterations is out of bounds.</exception>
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

    /// <summary>
    /// Gets whether the entries are decrypted in memory.
    /// </summary>
    public bool IsUnlocked => _entries is not null && _keyHandle is not null;

    /// <summary>
    /// Search the entries, ignoring case and accents; passwords are never searched.
    /// </summary>
    /// <param name="query">The searched text; every entry is returned when it is empty.</param>
    /// <returns>The matching entries.</returns>
    /// <exception cref="VaultException">The vault is locked.</exception>
    public IReadOnlyList<PasswordEntry> Search(string? query)
    {
        EnsureUnlocked();
        return PasswordEntrySearch.Filter(_entries!, query);
    }

    /// <summary>
    /// Get an entry.
    /// </summary>
    /// <param name="id">The identifier of the entry.</param>
    /// <returns>The entry; <c>null</c> when it does not exist.</returns>
    /// <exception cref="VaultException">The vault is locked.</exception>
    public PasswordEntry? Find(Guid id)
    {
        EnsureUnlocked();
        return _entries!.FirstOrDefault(entry => entry.Id == id);
    }

    /// <summary>
    /// Unlock the stored vault, or create and store an empty one when there is none.
    /// </summary>
    /// <param name="password">The master passphrase.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The passphrase is wrong, or too short for a new vault; the stored file is invalid.</exception>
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

            SetKey(await _crypto.CreateKeyAsync(password, _iterations, cancellationToken));
            _entries = [];
            try
            {
                await SaveAsync(cancellationToken);
            }
            catch
            {
                _entries = null;
                SetKey(null);
                throw;
            }

            StateChanged?.Invoke();
            return;
        }

        var (keyHandle, entries) = await OpenFileAsync(encryptedFile, password, cancellationToken);
        SetKey(keyHandle);
        _entries = entries;
        _storedFile = encryptedFile;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Add an entry and store the vault; the dates of the entry are set here.
    /// </summary>
    /// <param name="entry">The new entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The entry is invalid or already exists, or the vault cannot be stored: the entry is then not added.</exception>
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

    /// <summary>
    /// Update an entry and store the vault; the creation date is kept and the update date is set here.
    /// </summary>
    /// <param name="entry">The changed entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The entry is invalid or missing, or the vault cannot be stored: the entry is then left unchanged.</exception>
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

    /// <summary>
    /// Delete an entry and store the vault; nothing happens to the entries when it does not exist.
    /// </summary>
    /// <param name="id">The identifier of the entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The vault cannot be stored: the entry is then kept.</exception>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        var entries = _entries!;
        var previousEntries = entries.ToList();
        entries.RemoveAll(entry => entry.Id == id);
        await SaveChangesAsync(
            () =>
            {
                // The list itself is restored: the entries must not come back when the vault was locked in the meantime
                entries.Clear();
                entries.AddRange(previousEntries);
            },
            cancellationToken);
    }

    /// <summary>
    /// Get an encrypted backup of the vault, protected by its passphrase.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The content of the <c>.enc</c> file.</returns>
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
        var (keyHandle, entries) = await OpenFileAsync(encryptedFileJson, password, cancellationToken);
        _crypto.ForgetKey(keyHandle);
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
        var (keyHandle, entries) = await OpenFileAsync(encryptedFileJson, password, cancellationToken);
        try
        {
            await _storage.SaveAsync(encryptedFileJson, cancellationToken);
        }
        catch
        {
            _crypto.ForgetKey(keyHandle);
            throw;
        }

        SetKey(keyHandle);
        _entries = entries;
        _storedFile = encryptedFileJson;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Lock the vault: the decrypted entries and the key are released from memory.
    /// </summary>
    public void Lock()
    {
        _entries = null;
        SetKey(null);
        _storedFile = null;
        StateChanged?.Invoke();
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        EnsureUnlocked();
        var plaintext = JsonSerializer.Serialize(_entries, _jsonOptions);
        // Kept here: a save already started ends normally when the vault is locked in the meantime
        var keyHandle = _keyHandle!;
        var storedFile = _storedFile;
        var encryptedFile = await _crypto.EncryptAsync(keyHandle, plaintext, DateTimeOffset.UtcNow, cancellationToken);
        if (!await _storage.ReplaceAsync(storedFile, encryptedFile, cancellationToken))
        {
            throw new VaultException(VaultErrorCode.ModifiedElsewhere);
        }

        if (_keyHandle == keyHandle)
        {
            _storedFile = encryptedFile;
        }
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
    /// Read again the stored vault with the current key; lock the vault when it is gone or can no longer be opened
    /// with it (replaced by an import: another passphrase or another salt).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var storedFile = await _storage.LoadAsync(cancellationToken);
            if (storedFile is not null && _keyHandle is { } keyHandle)
            {
                var plaintext = await _crypto.DecryptAsync(keyHandle, storedFile, cancellationToken);
                var entries = DeserializeEntries(plaintext);
                if (_keyHandle != keyHandle)
                {
                    // Locked while reading: the entries must not come back
                    return;
                }

                _entries = entries;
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

    /// <summary>
    /// Open a file with its passphrase; its key is only kept when its content is valid.
    /// </summary>
    /// <param name="encryptedFileJson">The encrypted file.</param>
    /// <param name="password">The passphrase of the file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The handle of the key, to give to <see cref="SetKey"/> or to release, and the entries.</returns>
    private async Task<(string KeyHandle, List<PasswordEntry> Entries)> OpenFileAsync(string encryptedFileJson, string password, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);

        var opened = await _crypto.OpenAsync(encryptedFileJson, password, _iterations, cancellationToken);
        try
        {
            return (opened.KeyHandle, DeserializeEntries(opened.PlaintextJson));
        }
        catch
        {
            _crypto.ForgetKey(opened.KeyHandle);
            throw;
        }
    }

    /// <summary>
    /// Replace the key of the open vault and release the previous one.
    /// </summary>
    /// <param name="keyHandle">The handle of the new key; <c>null</c> when the vault is locked.</param>
    private void SetKey(string? keyHandle)
    {
        var previousHandle = _keyHandle;
        _keyHandle = keyHandle;
        if (previousHandle is not null)
        {
            _crypto.ForgetKey(previousHandle);
        }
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
            entries = JsonSerializer.Deserialize<List<PasswordEntry>>(plaintext, _jsonOptions);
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

    private static bool IsValidEntry(PasswordEntry entry)
    {
        return !string.IsNullOrWhiteSpace(entry.Label) &&
        !string.IsNullOrWhiteSpace(entry.Password) &&
        entry.Id != Guid.Empty &&
        entry.CreatedAt.Offset == TimeSpan.Zero &&
        entry.UpdatedAt.Offset == TimeSpan.Zero;
    }
}

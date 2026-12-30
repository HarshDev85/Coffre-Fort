namespace Vault.Core;

/// <summary>
/// The vault: unlocking, entries and backups. Decrypted entries are only kept in memory, until <see cref="Lock"/>.
/// </summary>
/// <remarks>
/// The passphrase is never kept: it gives a key, held by the encryption service and released when the vault is locked.
/// </remarks>
public sealed partial class VaultService
{
    // 100 ms
    private const long MaximumRandomTicks = 100 * TimeSpan.TicksPerMillisecond;
    private readonly IVaultStorage _storage;
    private readonly ICryptoService _crypto;
    private readonly int _iterations;
    // The changes are made one at a time: a merge received from another device may start while an entry is being saved
    private readonly SemaphoreSlim _turn = new(1);
    private VaultPayload? _content;
    // The user of the open vault, or of the last one: it only changes between two changes of the vault
    private VaultUser? _user;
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
    /// Raised when the vault is written to the local storage.
    /// </summary>
    public event Action? Saved;

    /// <summary>
    /// Gets whether the entries are decrypted in memory.
    /// </summary>
    public bool IsUnlocked => _content is not null && _keyHandle is not null;

    /// <summary>
    /// Gets the user of the open vault; <c>null</c> when it is locked.
    /// </summary>
    public VaultUser? User => IsUnlocked ? _user : null;

    /// <summary>
    /// Gets the name given to the user on another device, to take on this one (see <see cref="FollowRenamingAsync"/>);
    /// <c>null</c> when the user of the open vault already has it.
    /// </summary>
    public VaultUser? PendingUser => IsUnlocked && VaultUser.Parse(_content!.User?.Name) is { } user && user != _user ? user : null;

    /// <summary>
    /// Search the entries, ignoring case and accents; passwords are never searched.
    /// </summary>
    /// <param name="query">The searched text; every entry is returned when it is empty.</param>
    /// <returns>The matching entries.</returns>
    /// <exception cref="VaultException">The vault is locked.</exception>
    public IReadOnlyList<PasswordEntry> Search(string? query)
    {
        EnsureUnlocked();
        return PasswordEntrySearch.Filter(_content!.Entries, query);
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
        return _content!.Entries.FirstOrDefault(entry => entry.Id == id);
    }

    /// <summary>
    /// Unlock the stored vault of a user.
    /// </summary>
    /// <remarks>
    /// A vault stored before the application had users is given to the first user without vault who opens it with its passphrase.
    /// </remarks>
    /// <param name="user">The user.</param>
    /// <param name="password">The master passphrase.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The user has no vault (<see cref="VaultErrorCode.VaultNotFound"/>), the passphrase is wrong or the stored file is invalid.</exception>
    public async Task UnlockAsync(VaultUser user, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        using var turn = await EnterAsync(cancellationToken);
        var userFile = await _storage.LoadAsync(user, cancellationToken);
        var encryptedFile = userFile ?? await _storage.LoadUnnamedAsync(cancellationToken) ?? throw new VaultException(VaultErrorCode.VaultNotFound);
        var (keyHandle, content) = await OpenFileAsync(encryptedFile, password, cancellationToken);
        if (userFile is null)
        {
            await KeepKeyIfAsync(keyHandle, () => AssignUnnamedAsync(user, encryptedFile, encryptedFile, cancellationToken));
        }

        SetKey(keyHandle);
        _user = user;
        _content = content;
        _storedFile = encryptedFile;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Unlock the stored vault of a user without the passphrase (see <see cref="VaultBiometrics"/>).
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="open">Opens the stored file; its key is kept by the encryption service.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The user has no vault, or it cannot be opened.</exception>
    internal async Task UnlockAsync(VaultUser user, Func<string, Task<OpenedVaultFile>> open, CancellationToken cancellationToken)
    {
        using var turn = await EnterAsync(cancellationToken);
        var encryptedFile = await _storage.LoadAsync(user, cancellationToken) ?? throw new VaultException(VaultErrorCode.VaultNotFound);
        var (keyHandle, content) = ReadOpenedFile(await open(encryptedFile));
        SetKey(keyHandle);
        _user = user;
        _content = content;
        _storedFile = encryptedFile;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Create and store the empty vault of a user, which is then unlocked.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="password">The master passphrase.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The passphrase is too short, the user already has a vault or it cannot be stored: nothing is created.</exception>
    public async Task CreateAsync(VaultUser user, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (!VaultPassphrasePolicy.IsLongEnough(password))
        {
            throw new VaultException(VaultErrorCode.PassphraseTooShort);
        }

        using var turn = await EnterAsync(cancellationToken);
        SetKey(await _crypto.CreateKeyAsync(password, _iterations, cancellationToken));
        _user = user;
        _content = VaultPayload.CreateEmpty();
        _storedFile = null;
        try
        {
            // Stored now, so that the confirmed passphrase is the one kept
            await SaveAsync(cancellationToken);
        }
        catch
        {
            _content = null;
            SetKey(null);
            throw;
        }

        StateChanged?.Invoke();
    }

    /// <summary>
    /// Add an entry and store the vault; the dates of the entry are set here.
    /// </summary>
    /// <param name="entry">The new entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The entry is invalid, its identifier is or was already used, or the vault cannot be stored: the entry is then not added.</exception>
    public async Task AddAsync(PasswordEntry entry, CancellationToken cancellationToken = default)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        var entries = _content!.Entries;
        ValidateEntry(entry);
        if (entries.Any(existing => existing.Id == entry.Id) || _content.Deleted.Any(deletion => deletion.Id == entry.Id))
        {
            throw new VaultException(VaultErrorCode.DuplicateEntry);
        }

        var now = DateTimeOffset.UtcNow;
        var storedEntry = entry with { CreatedAt = now, UpdatedAt = now, PreviousDates = [], OtherVersions = [], Origin = null };
        entries.Add(storedEntry);
        await SaveChangesAsync(() => entries.Remove(storedEntry), cancellationToken);
    }

    /// <summary>
    /// Update an entry and store the vault; the creation date is kept and the update date is set here.
    /// </summary>
    /// <param name="entry">The changed entry.</param>
    /// <param name="editedVersion">
    /// The date of the version shown to the user when the change started. When the entry was changed on another device in the
    /// meantime, that change is kept in <see cref="PasswordEntry.OtherVersions"/> instead of being replaced unseen.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The entry is invalid or missing, or the vault cannot be stored: the entry is then left unchanged.</exception>
    public async Task UpdateAsync(PasswordEntry entry, DateTimeOffset? editedVersion = null, CancellationToken cancellationToken = default)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        ValidateEntry(entry);
        var entries = _content!.Entries;
        var index = entries.FindIndex(existing => existing.Id == entry.Id);
        if (index < 0)
        {
            throw new VaultException(VaultErrorCode.EntryNotFound);
        }

        var previousEntry = entries[index];
        var isReplaced = editedVersion is null || editedVersion == previousEntry.UpdatedAt;
        entries[index] = entry with
        {
            CreatedAt = previousEntry.CreatedAt,
            UpdatedAt = GetDateAfter(previousEntry.UpdatedAt),
            PreviousDates = isReplaced ? [.. previousEntry.PreviousDates, previousEntry.UpdatedAt] : previousEntry.PreviousDates,
            OtherVersions = isReplaced ? previousEntry.OtherVersions : [.. previousEntry.GetVersions()],
            Origin = previousEntry.Origin
        };
        await SaveChangesAsync(() => entries[index] = previousEntry, cancellationToken);
    }

    /// <summary>
    /// Keep one version of an entry changed on several devices, and store the vault.
    /// </summary>
    /// <remarks>
    /// The choice is a new change: when two devices choose differently, both choices are kept until the next one.
    /// </remarks>
    /// <param name="shownEntry">The entry as shown to the user: a version received since then is kept too.</param>
    /// <param name="version">The version to keep, one of the versions of <paramref name="shownEntry"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The entry is missing, or the vault cannot be stored: the entry is then left unchanged.</exception>
    public async Task KeepVersionAsync(PasswordEntry shownEntry, PasswordEntryVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shownEntry);
        ArgumentNullException.ThrowIfNull(version);
        var shownVersions = shownEntry.GetVersions().ToList();
        if (!shownVersions.Contains(version))
        {
            throw new ArgumentException("The version is not one of the entry.", nameof(version));
        }

        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        var entries = _content!.Entries;
        var index = entries.FindIndex(existing => existing.Id == shownEntry.Id);
        if (index < 0)
        {
            throw new VaultException(VaultErrorCode.EntryNotFound);
        }

        var previousEntry = entries[index];
        var replacedDates = previousEntry.GetVersions().Intersect(shownVersions).Select(replaced => replaced.UpdatedAt);
        entries[index] = previousEntry with
        {
            Label = version.Label,
            Username = version.Username,
            Password = version.Password,
            Url = version.Url,
            Description = version.Description,
            UpdatedAt = GetDateAfter(previousEntry.UpdatedAt),
            PreviousDates = [.. previousEntry.PreviousDates.Union(replacedDates).Order()],
            OtherVersions = [.. previousEntry.GetVersions().Except(shownVersions)]
        };
        await SaveChangesAsync(() => entries[index] = previousEntry, cancellationToken);
    }

    /// <summary>
    /// Delete an entry and store the vault, which keeps the date of the deletion; nothing changes when the entry does not exist.
    /// </summary>
    /// <param name="id">The identifier of the entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The vault cannot be stored: the entry is then kept.</exception>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        var (entries, deleted) = (_content!.Entries, _content.Deleted);
        if (Find(id) is not { } entry)
        {
            return;
        }

        var previousEntries = entries.ToList();
        var deletion = new DeletedEntry(id, GetDateAfter(entry.UpdatedAt)) { PreviousDates = entry.GetKnownDates() };
        entries.Remove(entry);
        deleted.Add(deletion);
        await SaveChangesAsync(
            () =>
            {
                // The list itself is restored: the entries must not come back when the vault was locked in the meantime
                entries.Clear();
                entries.AddRange(previousEntries);
                deleted.Remove(deletion);
            },
            cancellationToken);
    }

    /// <summary>
    /// Merge the vault of another device into this one, and store the result when it changes something.
    /// </summary>
    /// <remarks>
    /// An entry changed on both devices keeps the latest version, and the other one in <see cref="PasswordEntry.OtherVersions"/>.
    /// </remarks>
    /// <param name="user">The user whose vault must be open: it may have changed since the file was asked for.</param>
    /// <param name="encryptedFileJson">The encrypted vault of the other device, with the same passphrase and salt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> when this vault already holds everything.</returns>
    /// <exception cref="VaultException">The file is invalid, or has another key; the vault cannot be stored. Nothing is changed.</exception>
    public async Task<bool> MergeAsync(VaultUser user, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        using var turn = await EnterAsync(cancellationToken);
        EnsureOpen(user);

        var remote = ReadContent(await _crypto.DecryptAsync(_keyHandle!, encryptedFileJson, cancellationToken));
        // The vault may have been locked while decrypting
        EnsureUnlocked();
        var previous = _content!;
        var merged = VaultMerge.Merge(previous, remote);
        if (merged.Serialize() == previous.Serialize())
        {
            return false;
        }

        await SaveContentAsync(_ => merged, cancellationToken);
        return true;
    }

    /// <summary>
    /// Merge the vault of another device that has another passphrase, and take this passphrase: the two devices can then
    /// read each other again.
    /// </summary>
    /// <param name="user">The user whose vault must be open: it may have changed since the file was asked for.</param>
    /// <param name="encryptedFileJson">The encrypted vault of the other device.</param>
    /// <param name="password">The passphrase of the other device.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">
    /// The file is invalid or has another passphrase, or the vault cannot be stored: this vault keeps its entries and its passphrase.
    /// </exception>
    public async Task MergeAndAdoptPassphraseAsync(VaultUser user, string encryptedFileJson, string password, CancellationToken cancellationToken = default)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureOpen(user);
        var (keyHandle, remote) = await OpenFileAsync(encryptedFileJson, password, cancellationToken);
        await StoreWithKeyAsync(keyHandle, content => VaultMerge.Merge(content, remote), cancellationToken);
    }

    /// <summary>
    /// Change the name of the user, the passphrase of the vault, or both. The files already exported keep the previous ones.
    /// </summary>
    /// <param name="currentPassword">The current passphrase, checked again: an open vault left unattended must not be enough.</param>
    /// <param name="newUser">The user with the new name; <c>null</c> to keep the current one.</param>
    /// <param name="newPassword">The new passphrase; <c>null</c> to keep the current one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">
    /// The current passphrase is wrong, the new one is too short, the new name already has a vault on this device, or the vault
    /// is locked or cannot be stored: nothing is changed.
    /// </exception>
    public async Task ChangeAsync(string currentPassword, VaultUser? newUser, string? newPassword, CancellationToken cancellationToken = default)
    {
        if (newPassword is not null && !VaultPassphrasePolicy.IsLongEnough(newPassword))
        {
            throw new VaultException(VaultErrorCode.PassphraseTooShort);
        }

        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        // The key of the stored vault: it is kept when only the name changes
        var (keyHandle, _) = await OpenFileAsync(_storedFile!, currentPassword, cancellationToken);
        await KeepKeyIfAsync(keyHandle, () => EnsureNameIsFreeAsync(newUser, cancellationToken));
        if (newPassword is not null)
        {
            _crypto.ForgetKey(keyHandle);
            keyHandle = await _crypto.CreateKeyAsync(newPassword, _iterations, cancellationToken);
        }

        await StoreWithKeyAsync(
            keyHandle,
            content => newUser is null
                ? content
                : content with { User = new VaultUserName(newUser.Name, GetDateAfter(content.User?.ChangedAt ?? DateTimeOffset.MinValue)) },
            cancellationToken,
            newUser);
    }

    /// <summary>
    /// Take the name given to the user on another device (see <see cref="PendingUser"/>); nothing happens when there is none.
    /// </summary>
    /// <param name="user">The user whose vault must be open.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The new name already has a vault on this device, or the vault cannot be stored: the name is not changed.</exception>
    public async Task FollowRenamingAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureOpen(user);
        if (PendingUser is not { } newUser)
        {
            return;
        }

        await EnsureNameIsFreeAsync(newUser, cancellationToken);
        EnsureOpen(user);
        var storedFile = _storedFile!;
        if (!await _storage.RenameAsync(user, newUser, storedFile, storedFile, cancellationToken))
        {
            await ReloadAsync(cancellationToken);
            throw new VaultException(VaultErrorCode.ModifiedElsewhere);
        }

        _user = newUser;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Get an encrypted backup of the vault, protected by its passphrase.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The content of the <c>.enc</c> file.</returns>
    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        await SaveChangesAsync(() => { }, cancellationToken);
        return _storedFile!;
    }

    /// <summary>
    /// Encrypt a text with the key of the vault, to store a secret of this device outside the vault.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted text, in the format of a vault file.</returns>
    /// <exception cref="VaultException">The vault is locked.</exception>
    public Task<string> ProtectAsync(string text, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        return _crypto.EncryptAsync(_keyHandle!, text, DateTimeOffset.UtcNow, cancellationToken);
    }

    /// <summary>
    /// Decrypt a text encrypted by <see cref="ProtectAsync"/>.
    /// </summary>
    /// <param name="protectedText">The encrypted text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The text.</returns>
    /// <exception cref="VaultException">The vault is locked, or has another key than the one used to encrypt.</exception>
    public Task<string> UnprotectAsync(string protectedText, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        return _crypto.DecryptAsync(_keyHandle!, protectedText, cancellationToken);
    }

    /// <summary>
    /// Get the encrypted vault as it is stored, without saving it again.
    /// </summary>
    /// <param name="user">The user whose vault must be open.</param>
    /// <returns>The encrypted vault.</returns>
    /// <exception cref="VaultException">The vault of this user is not open.</exception>
    public string GetStoredFile(VaultUser user)
    {
        EnsureOpen(user);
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
        var (keyHandle, content) = await OpenFileAsync(encryptedFileJson, password, cancellationToken);
        _crypto.ForgetKey(keyHandle);
        return content.Entries.Count;
    }

    /// <summary>
    /// Replace the stored vault of a user by a backup file; the passphrase of the file becomes the passphrase of the vault.
    /// </summary>
    /// <remarks>
    /// When the user has no vault, the one stored before the application had users is replaced, if there is one.
    /// </remarks>
    /// <param name="user">The user; the backup may come from someone who has another name.</param>
    /// <param name="encryptedFileJson">The content of the backup file.</param>
    /// <param name="password">The passphrase of the backup file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task ImportAsync(VaultUser user, string encryptedFileJson, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        using var turn = await EnterAsync(cancellationToken);
        var (keyHandle, content) = await OpenFileAsync(encryptedFileJson, password, cancellationToken);
        // A renaming made since the backup is kept: the other devices may still have to follow it.
        // Any other name is forgotten: the vault would leave the user who imports it.
        var current = User == user ? _content : null;
        var userName = VaultUserName.GetLatest(content.User, current?.User);
        userName = VaultUser.Parse(userName?.Name) == user ? userName : null;
        // The keys of the user stay the ones known by the other people, even with the backup of somebody else
        var sharing = current?.Sharing ?? content.Sharing;
        await KeepKeyIfAsync(keyHandle, async () =>
        {
            if (userName != content.User || sharing != content.Sharing)
            {
                content = content with { User = userName, Sharing = sharing };
                encryptedFileJson = await _crypto.EncryptAsync(keyHandle, content.Serialize(), DateTimeOffset.UtcNow, cancellationToken);
            }

            if (await _storage.LoadAsync(user, cancellationToken) is null && await _storage.LoadUnnamedAsync(cancellationToken) is { } unnamedFile)
            {
                await AssignUnnamedAsync(user, unnamedFile, encryptedFileJson, cancellationToken);
            }
            else
            {
                await _storage.SaveAsync(user, encryptedFileJson, cancellationToken);
            }
        });

        SetKey(keyHandle);
        _user = user;
        _content = content;
        _storedFile = encryptedFileJson;
        StateChanged?.Invoke();
        Saved?.Invoke();
    }

    /// <summary>
    /// Lock the vault: the decrypted entries and the key are released from memory.
    /// </summary>
    public void Lock()
    {
        _content = null;
        SetKey(null);
        _storedFile = null;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Wait for the end of the change in progress; the next one starts when the result is disposed.
    /// </summary>
    private async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        return new Turn(_turn);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        EnsureUnlocked();
        var plaintext = _content!.Serialize();
        // Kept here: a save already started ends normally when the vault is locked in the meantime
        var keyHandle = _keyHandle!;
        var storedFile = _storedFile;
        var encryptedFile = await _crypto.EncryptAsync(keyHandle, plaintext, DateTimeOffset.UtcNow, cancellationToken);
        if (!await _storage.ReplaceAsync(_user!, storedFile, encryptedFile, cancellationToken))
        {
            throw new VaultException(VaultErrorCode.ModifiedElsewhere);
        }

        if (_keyHandle == keyHandle)
        {
            _storedFile = encryptedFile;
            Saved?.Invoke();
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
    /// Store the vault with another key, which becomes the one of the vault; the key is released when it is not used.
    /// </summary>
    /// <param name="keyHandle">The handle of the new key.</param>
    /// <param name="getContent">Get the content to store from the current one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="newUser">The user with a new name; <c>null</c> to keep the current one.</param>
    private async Task StoreWithKeyAsync(string keyHandle, Func<VaultPayload, VaultPayload> getContent, CancellationToken cancellationToken, VaultUser? newUser = null)
    {
        var isKeyUsed = false;
        try
        {
            // The vault may have been locked while the key was derived, or while encrypting
            EnsureUnlocked();
            var content = getContent(_content!);
            var encryptedFile = await _crypto.EncryptAsync(keyHandle, content.Serialize(), DateTimeOffset.UtcNow, cancellationToken);
            EnsureUnlocked();
            var isStored = newUser is null
                ? await _storage.ReplaceAsync(_user!, _storedFile, encryptedFile, cancellationToken)
                : await _storage.RenameAsync(_user!, newUser, _storedFile!, encryptedFile, cancellationToken);
            if (!isStored)
            {
                await ReloadAsync(cancellationToken);
                throw new VaultException(VaultErrorCode.ModifiedElsewhere);
            }

            _user = newUser ?? _user;

            if (!IsUnlocked)
            {
                // Locked while storing: not a failure, only the new name and passphrase open the vault from now on
                return;
            }

            SetKey(keyHandle);
            isKeyUsed = true;
            _content = content;
            _storedFile = encryptedFile;
        }
        finally
        {
            if (!isKeyUsed)
            {
                _crypto.ForgetKey(keyHandle);
            }
        }

        StateChanged?.Invoke();
        Saved?.Invoke();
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
            var storedFile = await _storage.LoadAsync(_user!, cancellationToken);
            if (storedFile is not null && _keyHandle is { } keyHandle)
            {
                var plaintext = await _crypto.DecryptAsync(keyHandle, storedFile, cancellationToken);
                var content = ReadContent(plaintext);
                if (_keyHandle != keyHandle)
                {
                    // Locked while reading: the entries must not come back
                    return;
                }

                _content = content;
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
    /// <returns>The handle of the key, to give to <see cref="SetKey"/> or to release, and the content.</returns>
    private async Task<(string KeyHandle, VaultPayload Content)> OpenFileAsync(string encryptedFileJson, string password, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);

        return ReadOpenedFile(await _crypto.OpenAsync(encryptedFileJson, password, _iterations, cancellationToken));
    }

    /// <summary>
    /// Read the content of an opened file; its key is released when the content is not valid.
    /// </summary>
    private (string KeyHandle, VaultPayload Content) ReadOpenedFile(OpenedVaultFile opened)
    {
        try
        {
            return (opened.KeyHandle, ReadContent(opened.PlaintextJson));
        }
        catch
        {
            _crypto.ForgetKey(opened.KeyHandle);
            throw;
        }
    }

    /// <summary>
    /// Check that a new name does not belong to another user of this device.
    /// </summary>
    private async Task EnsureNameIsFreeAsync(VaultUser? newUser, CancellationToken cancellationToken)
    {
        if (newUser is not null && newUser != _user && await _storage.LoadAsync(newUser, cancellationToken) is not null)
        {
            throw new VaultException(VaultErrorCode.UserNameTaken);
        }
    }

    /// <summary>
    /// Give the vault without user to a user (see <see cref="IVaultStorage.AssignUnnamedAsync"/>).
    /// </summary>
    private async Task AssignUnnamedAsync(VaultUser user, string expectedFile, string encryptedFile, CancellationToken cancellationToken)
    {
        if (!await _storage.AssignUnnamedAsync(user, expectedFile, encryptedFile, cancellationToken))
        {
            throw new VaultException(VaultErrorCode.ModifiedElsewhere);
        }
    }

    /// <summary>
    /// Run an action that must succeed before a new key is used; the key is released when it fails.
    /// </summary>
    private async Task KeepKeyIfAsync(string keyHandle, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch
        {
            _crypto.ForgetKey(keyHandle);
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

    private void EnsureOpen(VaultUser user)
    {
        if (User != user)
        {
            throw new VaultException(VaultErrorCode.Locked);
        }
    }

    /// <summary>
    /// Get the date of a change: the current date, or just after the previous change when the clock is behind
    /// (another device may have a wrong one), so that the last change always has the latest date.
    /// </summary>
    /// <remarks>
    /// A date identifies a version: with the same one on two devices, a merge could drop a version nobody replaced.
    /// The random part avoids it, above all when both clocks are behind and both dates follow the same change.
    /// </remarks>
    /// <param name="previousDate">The date of the previous change.</param>
    /// <returns>The date of the new change.</returns>
    private static DateTimeOffset GetDateAfter(DateTimeOffset previousDate)
    {
        var now = DateTimeOffset.UtcNow;
        return (now > previousDate ? now : previousDate).AddTicks(Random.Shared.NextInt64(1, MaximumRandomTicks));
    }

    private static VaultPayload ReadContent(string plaintext)
    {
        var content = VaultPayload.Deserialize(plaintext);
        // An identifier is only used once, by an entry or by a deletion
        var ids = new HashSet<Guid>();
        foreach (var entry in content.Entries)
        {
            if (entry is null || !IsValidEntry(entry) || !ids.Add(entry.Id))
            {
                throw new VaultException(VaultErrorCode.InvalidContent);
            }
        }

        foreach (var deletion in content.Deleted)
        {
            if (deletion is null || deletion.Id == Guid.Empty || !IsUtc(deletion.DeletedAt) || !AreValidDates(deletion.PreviousDates) || !ids.Add(deletion.Id))
            {
                throw new VaultException(VaultErrorCode.InvalidContent);
            }
        }

        if (content.User is { } userName && (VaultUser.Parse(userName.Name) is null || !IsUtc(userName.ChangedAt)))
        {
            throw new VaultException(VaultErrorCode.InvalidContent);
        }

        if (content.Sharing?.IsValid() == false)
        {
            throw new VaultException(VaultErrorCode.InvalidContent);
        }

        return content;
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
        return entry.Id != Guid.Empty &&
            IsUtc(entry.CreatedAt) &&
            AreValidDates(entry.PreviousDates) &&
            entry.OtherVersions is not null &&
            entry.Origin is null or { SenderKey: not null, ShareIds: not null } &&
            entry.GetVersions().All(IsValidVersion);
    }

    private static bool IsValidVersion(PasswordEntryVersion version)
    {
        return version is not null &&
            !string.IsNullOrWhiteSpace(version.Label) &&
            !string.IsNullOrWhiteSpace(version.Password) &&
            IsUtc(version.UpdatedAt);
    }

    private static bool AreValidDates(IReadOnlyList<DateTimeOffset> dates)
    {
        return dates is not null && dates.All(IsUtc);
    }

    private static bool IsUtc(DateTimeOffset date)
    {
        return date.Offset == TimeSpan.Zero;
    }

    private sealed class Turn(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose()
        {
            semaphore.Release();
        }
    }
}

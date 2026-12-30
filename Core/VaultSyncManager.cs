namespace Vault.Core;

/// <summary>
/// State of the synchronisation of this device.
/// </summary>
public enum VaultSyncState
{
    /// <summary>The synchronisation is not enabled on this device, or its settings are not read yet.</summary>
    Disabled,

    /// <summary>An exchange is in progress.</summary>
    Running,

    /// <summary>The vault was exchanged with the remote folder since its last change.</summary>
    Synchronized,

    /// <summary>The password of the account cannot be read with the key of this vault (another passphrase): it must be typed again.</summary>
    PasswordRequired,

    /// <summary>The last exchange failed (see <see cref="VaultSyncManager.LastError"/>); the vault is complete on this device.</summary>
    Failed
}

/// <summary>
/// Runs the synchronisation: when the vault is unlocked, after each change and on demand.
/// </summary>
/// <remarks>
/// The password of the account is only decrypted for the time of an exchange. A failure never prevents from using the
/// vault: it is kept in <see cref="State"/>, and the next change or unlocking tries again.
/// </remarks>
public sealed class VaultSyncManager
{
    private readonly VaultService _vault;
    private readonly VaultSynchronizer _synchronizer;
    private readonly IVaultRemote _remote;
    private readonly IVaultSyncSettingsStorage _storage;
    private readonly TimeProvider _timeProvider;
    private bool _wasUnlocked;
    // The user whose settings, devices and dates are shown
    private VaultUser? _user;
    // An exchange was asked for since the start of the one in progress
    private bool _requested;
    // The key of the vault is being replaced: the exchanges wait for the password encrypted with the new one
    private bool _isKeyChanging;
    private Task _exchange = Task.CompletedTask;

    /// <summary>
    /// Initializes a new instance of the <see cref="VaultSyncManager"/> class.
    /// </summary>
    /// <param name="vault">The vault of this device.</param>
    /// <param name="synchronizer">The exchange with the remote folder.</param>
    /// <param name="remote">The remote folder, to check an account.</param>
    /// <param name="storage">The storage of the settings.</param>
    /// <param name="timeProvider">The clock.</param>
    public VaultSyncManager(VaultService vault, VaultSynchronizer synchronizer, IVaultRemote remote, IVaultSyncSettingsStorage storage, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(synchronizer);
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _vault = vault;
        _synchronizer = synchronizer;
        _remote = remote;
        _storage = storage;
        _timeProvider = timeProvider;
        // This object and the vault have the same lifetime: no need to unsubscribe
        _vault.StateChanged += OnVaultStateChanged;
        _vault.Saved += Request;
    }

    /// <summary>
    /// Raised when the state changes.
    /// </summary>
    public event Action? Changed;

    /// <summary>Gets the state of the synchronisation.</summary>
    public VaultSyncState State { get; private set; }

    /// <summary>Gets the settings of this device; <c>null</c> when the synchronisation is disabled.</summary>
    public VaultSyncSettings? Settings { get; private set; }

    /// <summary>Gets the reason of the last failure; only useful in the state <see cref="VaultSyncState.Failed"/>.</summary>
    public Exception? LastError { get; private set; }

    /// <summary>Gets the date of the last successful exchange since the application was started.</summary>
    public DateTimeOffset? LastSuccess { get; private set; }

    /// <summary>Gets the other devices, as found by the last successful exchange.</summary>
    public IReadOnlyList<VaultSyncDevice> Devices { get; private set; } = [];

    /// <summary>
    /// Enable the synchronisation, or change its account; the account is checked first.
    /// </summary>
    /// <param name="deviceName">The name of this device; not used when the synchronisation is already enabled.</param>
    /// <param name="user">The account of the remote folder.</param>
    /// <param name="password">The password of the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The folder is unreachable or refuses the account, or the vault is locked: nothing is changed.</exception>
    public async Task EnableAsync(string deviceName, string user, string password, CancellationToken cancellationToken = default)
    {
        var vaultUser = GetUser();
        await _remote.ListAsync(vaultUser.Id, new VaultRemoteCredentials(user, password), cancellationToken);
        var current = await _storage.LoadSettingsAsync(vaultUser, cancellationToken);
        EnsureOpen(vaultUser);
        var protectedPassword = await _vault.ProtectAsync(password, cancellationToken);
        var settings = current is null
            ? new VaultSyncSettings(VaultSyncSettings.CreateFileName(deviceName), user, protectedPassword)
            : current with { User = user, ProtectedPassword = protectedPassword };
        await _storage.SaveSettingsAsync(vaultUser, settings, cancellationToken);
        EnsureOpen(vaultUser);
        Settings = settings;
        Request();
    }

    /// <summary>
    /// Merge the vault of a device that has another passphrase, and take this passphrase on this device.
    /// </summary>
    /// <param name="fileName">The file of the other device (see <see cref="Devices"/>).</param>
    /// <param name="passphrase">The passphrase of the other device.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The passphrase is wrong, the folder is unreachable or the vault cannot be stored: nothing is changed.</exception>
    public Task AdoptPassphraseAsync(string fileName, string passphrase, CancellationToken cancellationToken = default)
    {
        return ChangeKeyAsync(
            async (user, credentials) =>
            {
                var file = await _remote.ReadAsync(user.Id, fileName, credentials ?? throw new VaultException(VaultErrorCode.DecryptionFailed), cancellationToken)
                    ?? throw new VaultException(VaultErrorCode.RemoteFailed);
                await _vault.MergeAndAdoptPassphraseAsync(user, file, passphrase, cancellationToken);
            },
            cancellationToken);
    }

    /// <summary>
    /// Change the passphrase of the vault of this device, whether it is synchronised or not. The other devices must then
    /// take the new one (see <see cref="AdoptPassphraseAsync"/>).
    /// </summary>
    /// <param name="currentPassphrase">The current passphrase.</param>
    /// <param name="newPassphrase">The new passphrase.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The current passphrase is wrong, the new one is too short or the vault cannot be stored: nothing is changed.</exception>
    public Task ChangePassphraseAsync(string currentPassphrase, string newPassphrase, CancellationToken cancellationToken = default)
    {
        return ChangeKeyAsync((_, _) => _vault.ChangePassphraseAsync(currentPassphrase, newPassphrase, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Delete the file of a device that is no longer used; its entries are merged first.
    /// </summary>
    /// <param name="device">The device, one of <see cref="Devices"/>. When its file could not be merged, what it holds is lost: the user must have accepted it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The file became unreadable since the last exchange, or the folder is unreachable: the file is kept.</exception>
    public async Task RemoveDeviceAsync(VaultSyncDevice device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        var user = GetUser();
        var (settings, credentials) = await OpenSettingsAsync(user, cancellationToken);
        if (string.Equals(device.FileName, settings.FileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The file of this device cannot be removed.", nameof(device));
        }

        await _synchronizer.RemoveAsync(user, device.FileName, device.Problem is not null, credentials, cancellationToken);
        Devices = [.. Devices.Where(other => other.FileName != device.FileName)];
        Request();
    }

    /// <summary>
    /// Disable the synchronisation on this device; its file stays in the remote folder.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task DisableAsync(CancellationToken cancellationToken = default)
    {
        await _storage.SaveSettingsAsync(GetUser(), null, cancellationToken);
        Settings = null;
        Devices = [];
        LastSuccess = null;
        SetState(VaultSyncState.Disabled);
    }

    /// <summary>
    /// Exchange the vault now.
    /// </summary>
    /// <returns>A task that ends with the exchange; it never fails (see <see cref="State"/>).</returns>
    public Task SynchronizeAsync()
    {
        Request();
        return _exchange;
    }

    /// <summary>
    /// Replace the key of the vault between two exchanges, then encrypt the password of the account with the new one.
    /// </summary>
    /// <param name="change">The change; it receives the user of the vault and the account, or <c>null</c> when there is none that can be read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    private async Task ChangeKeyAsync(Func<VaultUser, VaultRemoteCredentials?, Task> change, CancellationToken cancellationToken)
    {
        _isKeyChanging = true;
        try
        {
            var user = GetUser();
            await _exchange;
            var settings = await _storage.LoadSettingsAsync(user, cancellationToken);
            VaultRemoteCredentials? credentials = null;
            if (settings is not null)
            {
                try
                {
                    credentials = new VaultRemoteCredentials(settings.User, await _vault.UnprotectAsync(settings.ProtectedPassword, cancellationToken));
                }
                catch (VaultException ex) when (ex.Code == VaultErrorCode.DecryptionFailed)
                {
                    // The password already had to be typed again: it still does after the change
                }
            }

            EnsureOpen(user);
            await change(user, credentials);
            if (settings is not null && credentials is not null)
            {
                await KeepPasswordAsync(user, settings, credentials.Password);
            }
        }
        finally
        {
            _isKeyChanging = false;
            Request();
        }
    }

    /// <summary>
    /// Encrypt the password of the account with the new key. The passphrase is already changed: a failure is not reported
    /// as one of the change, the password only has to be typed again (see <see cref="VaultSyncState.PasswordRequired"/>).
    /// </summary>
    private async Task KeepPasswordAsync(VaultUser user, VaultSyncSettings settings, string password)
    {
        try
        {
            EnsureOpen(user);
            settings = settings with { ProtectedPassword = await _vault.ProtectAsync(password) };
            await _storage.SaveSettingsAsync(user, settings);
            EnsureOpen(user);
            Settings = settings;
        }
        catch (VaultException)
        {
            // The next exchange asks for the password
        }
    }

    /// <summary>
    /// Read the settings and decrypt the account they hold.
    /// </summary>
    private async Task<(VaultSyncSettings Settings, VaultRemoteCredentials Credentials)> OpenSettingsAsync(VaultUser user, CancellationToken cancellationToken)
    {
        var settings = await _storage.LoadSettingsAsync(user, cancellationToken) ?? throw new InvalidOperationException("The synchronisation is disabled.");
        var password = await _vault.UnprotectAsync(settings.ProtectedPassword, cancellationToken);
        return (settings, new VaultRemoteCredentials(settings.User, password));
    }

    private void OnVaultStateChanged()
    {
        // Also raised when the vault is reloaded or merged: only the unlocking starts an exchange
        var unlocked = _vault.IsUnlocked;
        if (unlocked && !_wasUnlocked)
        {
            if (_vault.User != _user)
            {
                // Nothing of the previous user must be shown
                _user = _vault.User;
                Settings = null;
                Devices = [];
                LastSuccess = null;
                LastError = null;
                SetState(VaultSyncState.Disabled);
            }

            Request();
        }

        _wasUnlocked = unlocked;
    }

    private void Request()
    {
        _requested = true;
        if (_exchange.IsCompleted && !_isKeyChanging)
        {
            _exchange = RunAsync();
        }
    }

    private async Task RunAsync()
    {
        // Let the caller end first: a change of the vault is still in progress when it is reported
        await Task.Yield();
        while (_requested && !_isKeyChanging)
        {
            _requested = false;
            try
            {
                await ExchangeAsync();
            }
            catch (Exception ex)
            {
                LastError = ex;
                // Locked meanwhile: not a failure, the next unlocking starts again
                SetState(ex is VaultException { Code: VaultErrorCode.Locked } ? VaultSyncState.Disabled : VaultSyncState.Failed);
            }
        }
    }

    private async Task ExchangeAsync()
    {
        var user = GetUser();
        var storedSettings = await _storage.LoadSettingsAsync(user);
        EnsureOpen(user);
        Settings = storedSettings;
        if (Settings is not { } settings)
        {
            SetState(VaultSyncState.Disabled);
            return;
        }

        SetState(VaultSyncState.Running);
        string password;
        try
        {
            password = await _vault.UnprotectAsync(settings.ProtectedPassword);
        }
        catch (VaultException ex) when (ex.Code == VaultErrorCode.DecryptionFailed)
        {
            SetState(VaultSyncState.PasswordRequired);
            return;
        }

        var credentials = new VaultRemoteCredentials(settings.User, password);
        var devices = await _synchronizer.SynchronizeAsync(user, settings.FileName, credentials);
        if (settings.FormerFolder is { } formerFolder)
        {
            await LeaveFolderAsync(user, formerFolder, settings.FileName, credentials);
        }

        EnsureOpen(user);
        if (Settings is null)
        {
            // Disabled during the exchange
            return;
        }

        Devices = devices;
        LastSuccess = _timeProvider.GetUtcNow();
        SetState(VaultSyncState.Synchronized);
    }

    /// <summary>
    /// Delete the file of this device in the folder it used before, then remember that it is done.
    /// </summary>
    private async Task LeaveFolderAsync(VaultUser user, string formerFolder, string fileName, VaultRemoteCredentials credentials)
    {
        await _synchronizer.LeaveFolderAsync(user, formerFolder, fileName, credentials);
        EnsureOpen(user);
        // Read again: the settings may have been changed or removed during the exchange
        if (await _storage.LoadSettingsAsync(user) is { } settings && settings.FormerFolder == formerFolder)
        {
            settings = settings with { FormerFolder = null };
            await _storage.SaveSettingsAsync(user, settings);
            EnsureOpen(user);
            Settings = settings;
        }
    }

    private VaultUser GetUser()
    {
        return _vault.User ?? throw new VaultException(VaultErrorCode.Locked);
    }

    /// <summary>
    /// Check that the vault of a user is still open: another one may have been opened during an exchange.
    /// </summary>
    private void EnsureOpen(VaultUser user)
    {
        if (_vault.User != user)
        {
            throw new VaultException(VaultErrorCode.Locked);
        }
    }

    private void SetState(VaultSyncState state)
    {
        State = state;
        Changed?.Invoke();
    }
}

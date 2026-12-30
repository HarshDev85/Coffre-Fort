using Vault.Client.Services;

namespace Vault.Client.Shared;

/// <summary>
/// Navigation menus of the application.
/// </summary>
public partial class MenuConfiguration : LgComponentBase
{

    private bool _syncShown;
    private bool _passphraseShown;
    private bool _biometricsShown;
    private bool _biometricsAvailable;

    #region dependencies injections

    /// <summary>
    /// The vault business service, used to show and run the "Lock" action.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// The automatic lock, that can be put on hold from the menu.
    /// </summary>
    [Inject]
    public VaultAutoLock AutoLock { get; set; } = default!;

    /// <summary>
    /// The activity monitor of the automatic lock, started with the menu (always displayed).
    /// </summary>
    [Inject]
    public VaultActivityMonitor ActivityMonitor { get; set; } = default!;

    /// <summary>
    /// The synchronisation of this device, started with the menu (always displayed).
    /// </summary>
    [Inject]
    public VaultSyncManager SyncManager { get; set; } = default!;

    /// <summary>
    /// The opening with biometrics, only offered on a compatible device.
    /// </summary>
    [Inject]
    public VaultBiometrics Biometrics { get; set; } = default!;

    #endregion

    private string SyncText => "vaultSyncMenu".Translate(VaultSyncStatus.GetText(SyncManager));

    private bool IsSynchronizing => SyncManager.State == VaultSyncState.Running;

    #region methods

    /// <summary>
    /// Subscribe to the vault state.
    /// </summary>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        VaultService.StateChanged += OnVaultStateChanged;
        SyncManager.Changed += StateHasChanged;
    }

    /// <summary>
    /// Start the activity monitor of the automatic lock, and check what the device can do.
    /// </summary>
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        await ActivityMonitor.StartAsync();
        _biometricsAvailable = await Biometrics.IsAvailableAsync();
    }

    /// <summary>
    /// Unsubscribe from the vault state.
    /// </summary>
    /// <param name="disposing">Indicates whether managed resources are released.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VaultService.StateChanged -= OnVaultStateChanged;
            SyncManager.Changed -= StateHasChanged;
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Show or hide the "Lock" action; a locked vault also closes the dialogs.
    /// </summary>
    private void OnVaultStateChanged()
    {
        _syncShown &= VaultService.IsUnlocked;
        _passphraseShown &= VaultService.IsUnlocked;
        _biometricsShown &= VaultService.IsUnlocked;
        StateHasChanged();
    }

    /// <summary>
    /// Put the automatic lock on hold, or start it again.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void ToggleAutoLock(ActionEventArgs args)
    {
        AutoLock.ToggleHold();
    }

    /// <summary>
    /// Exchange the vault now, and tell the result; the window is opened when the password of the account must be typed again.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private async Task SynchronizeAsync(ActionEventArgs args)
    {
        if (IsSynchronizing)
        {
            return;
        }

        await SyncManager.SynchronizeAsync();
        if (!VaultService.IsUnlocked)
        {
            return;
        }

        switch (SyncManager.State)
        {
            case VaultSyncState.Synchronized:
                ShowSuccess("#vaultSyncSuccess");
                break;
            case VaultSyncState.PasswordRequired:
                _syncShown = true;
                break;
            case VaultSyncState.Failed:
                ShowWarning(VaultSyncStatus.GetText(SyncManager));
                break;
        }
    }

    private void OpenSync(ActionEventArgs args)
    {
        _syncShown = true;
    }

    private void CloseSync()
    {
        _syncShown = false;
    }

    private void OpenPassphrase(ActionEventArgs args)
    {
        _passphraseShown = true;
    }

    private void ClosePassphrase()
    {
        _passphraseShown = false;
    }

    private void OpenBiometrics(ActionEventArgs args)
    {
        _biometricsShown = true;
    }

    private void CloseBiometrics()
    {
        _biometricsShown = false;
    }

    /// <summary>
    /// Lock the vault: the decrypted entries and the key are released from memory.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void Lock(ActionEventArgs args)
    {
        VaultService.Lock();
    }

    #endregion

}

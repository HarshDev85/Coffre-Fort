using Vault.Client.Services;

namespace Vault.Client.Shared;

/// <summary>
/// Navigation menus of the application.
/// </summary>
public partial class MenuConfiguration : LgComponentBase
{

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

    #endregion

    #region methods

    /// <summary>
    /// Subscribe to the vault state.
    /// </summary>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        VaultService.StateChanged += OnVaultStateChanged;
    }

    /// <summary>
    /// Start the activity monitor of the automatic lock.
    /// </summary>
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        await ActivityMonitor.StartAsync();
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
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Show or hide the "Lock" action.
    /// </summary>
    private void OnVaultStateChanged()
    {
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
    /// Lock the vault: the decrypted entries and the key are released from memory.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void Lock(ActionEventArgs args)
    {
        VaultService.Lock();
    }

    #endregion

}

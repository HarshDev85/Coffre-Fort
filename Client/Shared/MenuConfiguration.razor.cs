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
    /// Lock the vault: decrypted entries and master passphrase are released from memory.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void Lock(ActionEventArgs args)
    {
        VaultService.Lock();
    }

    #endregion

}

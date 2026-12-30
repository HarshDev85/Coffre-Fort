using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// The copies received from other users that wait for an answer, above the list of entries.
/// </summary>
public partial class VaultSharesPanel : LgComponentBase
{

    #region fields

    private Guid? _openedId;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the synchronisation of this device.
    /// </summary>
    [Inject]
    public VaultSyncManager Manager { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked with the identifier of the entry added or updated.
    /// </summary>
    [Parameter]
    public EventCallback<Guid> OnAccepted { get; set; }

    #endregion

    #region methods

    /// <summary>
    /// Subscribe to the state of the synchronisation.
    /// </summary>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        Manager.Changed += StateHasChanged;
    }

    /// <summary>
    /// Unsubscribe from the state of the synchronisation.
    /// </summary>
    /// <param name="disposing">Indicates whether managed resources are released.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Manager.Changed -= StateHasChanged;
        }

        base.Dispose(disposing);
    }

    private async Task RemoveUnreadableAsync(ActionEventArgs args)
    {
        try
        {
            await Manager.RemoveUnreadableSharesAsync();
        }
        catch (Exception ex)
        {
            ShowError(VaultErrors.GetMessage(ex));
        }
    }

    #endregion

}

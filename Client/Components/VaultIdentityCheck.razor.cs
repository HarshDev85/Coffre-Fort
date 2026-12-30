using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Asks to compare the code of another user whose keys or name changed since the last exchange. Shows nothing otherwise.
/// </summary>
public partial class VaultIdentityCheck : LgComponentBase
{

    #region fields

    private bool _busy;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the vault service.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// Gets or sets the identity to check.
    /// </summary>
    [Parameter, EditorRequired]
    public ShareIdentity Identity { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked once the identity is confirmed.
    /// </summary>
    [Parameter]
    public EventCallback OnConfirmed { get; set; }

    private ShareTrust Trust => VaultService.IsUnlocked ? VaultService.GetTrust(Identity) : ShareTrust.Unknown;

    #endregion

    #region methods

    private async Task ConfirmAsync(ActionEventArgs args)
    {
        _busy = true;
        try
        {
            await VaultService.ConfirmIdentityAsync(Identity);
            await OnConfirmed.InvokeAsync();
        }
        catch (Exception ex)
        {
            ShowError(VaultErrors.GetMessage(ex));
        }
        finally
        {
            _busy = false;
        }
    }

    #endregion

}

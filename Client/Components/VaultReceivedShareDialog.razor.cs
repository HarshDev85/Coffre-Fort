using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Shows a copy received from another user, without its password, to accept or refuse it.
/// </summary>
public partial class VaultReceivedShareDialog : LgComponentBase
{

    #region fields

    private bool _busy;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the synchronisation of this device.
    /// </summary>
    [Inject]
    public VaultSyncManager Manager { get; set; } = default!;

    /// <summary>
    /// Gets or sets the vault service.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// Gets or sets the received copy.
    /// </summary>
    [Parameter, EditorRequired]
    public ReceivedShare Share { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked with the identifier of the entry added or updated.
    /// </summary>
    [Parameter]
    public EventCallback<Guid> OnAccepted { get; set; }

    /// <summary>
    /// Gets or sets the callback invoked when the dialog is closed.
    /// </summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private bool CanAccept => VaultService.IsUnlocked && VaultService.GetTrust(Share.Sender) is ShareTrust.Confirmed or ShareTrust.Unknown;

    private PasswordEntry? Known => CanAccept ? VaultService.FindSharedEntry(Share) : null;

    #endregion

    #region methods

    private Task AcceptAsync(Guid? updatedEntryId)
    {
        return AnswerAsync(async () =>
        {
            var entryId = await Manager.AcceptShareAsync(Share, updatedEntryId);
            ShowSuccess(updatedEntryId is null ? "#vaultShareAdded" : "#vaultShareUpdated");
            await OnAccepted.InvokeAsync(entryId);
        });
    }

    private Task RefuseAsync(ActionEventArgs args)
    {
        return AnswerAsync(() => Manager.RefuseShareAsync(Share));
    }

    private async Task AnswerAsync(Func<Task> answer)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await answer();
            await OnClose.InvokeAsync();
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

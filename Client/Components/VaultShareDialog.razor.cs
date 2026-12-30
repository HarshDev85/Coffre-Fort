using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Sends a copy of an entry to another user. Only shown while the vault is unlocked and the synchronisation enabled.
/// </summary>
public partial class VaultShareDialog : LgComponentBase
{

    #region fields

    // Null until the list is received
    private IReadOnlyList<ShareIdentity>? _recipients;
    private string? _recipientKey;
    private bool _includesDescription;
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
    /// Gets or sets the entry to send.
    /// </summary>
    [Parameter, EditorRequired]
    public PasswordEntry Entry { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked when the dialog is closed.
    /// </summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private ShareIdentity? Recipient => _recipients?.FirstOrDefault(recipient => recipient.SigningKey == _recipientKey);

    private bool CanSend => Recipient is { } recipient && VaultService.IsUnlocked && VaultService.GetTrust(recipient) is ShareTrust.Confirmed or ShareTrust.Unknown;

    #endregion

    #region methods

    /// <summary>
    /// List the other users.
    /// </summary>
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _busy = true;
        try
        {
            _recipients = await Manager.ListRecipientsAsync();
            _recipientKey = _recipients.Count == 1 ? _recipients[0].SigningKey : null;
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

    private Task RetryAsync(ActionEventArgs args)
    {
        return LoadAsync();
    }

    private async Task SendAsync(ActionEventArgs args)
    {
        if (_busy || !CanSend || Recipient is not { } recipient)
        {
            return;
        }

        _busy = true;
        try
        {
            // Not cancelled with the click: the file would be sent without the message that says so
            await Manager.ShareAsync(recipient, Entry.Id, _includesDescription);
            ShowSuccess("vaultShareSent".Translate(recipient.Name));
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

    private Task CancelAsync(ActionEventArgs args)
    {
        return OnClose.InvokeAsync();
    }

    #endregion

}

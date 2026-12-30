using Microsoft.AspNetCore.Components.Forms;
using System.ComponentModel.DataAnnotations;
using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// The two ways to move the vault between devices, side by side: an encrypted file, or the synchronisation by WebDAV.
/// Only shown while the vault is unlocked.
/// </summary>
public partial class VaultSyncDialog : LgComponentBase
{

    #region fields

    private const string MANUAL_TAB = "manual";
    private const string WEBDAV_TAB = "webdav";
    private string _defaultTab = MANUAL_TAB;
    private readonly SyncForm _form = new();
    private bool _busy;
    private bool _changingAccount;
    // The file of a device that has another passphrase, while this passphrase is asked for
    private string? _fileToOpen;
    private readonly PassphraseForm _passphraseForm = new();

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
    /// Gets or sets the remote folder, used to suggest the name of this device.
    /// </summary>
    [Inject]
    public WebDavVaultRemote Remote { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked when the dialog is closed.
    /// </summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private int EntriesToCompare => VaultService.Search(null).Count(entry => entry.OtherVersions.Count > 0);

    private bool IsFormShown => Manager.Settings is null || Manager.State == VaultSyncState.PasswordRequired || _changingAccount;

    #endregion

    #region methods

    /// <summary>
    /// Open the synchronisation first when it is enabled.
    /// </summary>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        _defaultTab = Manager.Settings is null ? MANUAL_TAB : WEBDAV_TAB;
    }

    /// <summary>
    /// Subscribe to the state of the synchronisation and suggest a name for this device.
    /// </summary>
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        Manager.Changed += StateHasChanged;
        _form.User = Manager.Settings?.User ?? string.Empty;
        // Not used when the synchronisation is already enabled, but the field is required
        _form.DeviceName = await Remote.SuggestDeviceNameAsync();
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

    /// <summary>
    /// Check the account, then enable the synchronisation or change its account.
    /// </summary>
    /// <param name="editContext">The form context.</param>
    private async Task EnableAsync(EditContext editContext)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await Manager.EnableAsync(_form.DeviceName, _form.User.Trim(), _form.Password);
            _form.Password = string.Empty;
            _changingAccount = false;
            ShowSuccess("#vaultSyncEnabled");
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

    /// <summary>
    /// Merge the vault of a device that has another passphrase, which becomes the one of this device.
    /// </summary>
    /// <param name="editContext">The form context.</param>
    private async Task AdoptPassphraseAsync(EditContext editContext)
    {
        if (_busy || _fileToOpen is null)
        {
            return;
        }

        _busy = true;
        try
        {
            await Manager.AdoptPassphraseAsync(_fileToOpen, _passphraseForm.Passphrase);
            ClosePassphraseForm();
            ShowSuccess("#vaultSyncAdopted");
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

    private void CancelPassphrase(ActionEventArgs args)
    {
        ClosePassphraseForm();
    }

    private void ClosePassphraseForm()
    {
        _passphraseForm.Passphrase = string.Empty;
        _fileToOpen = null;
    }

    private async Task DisableAsync(ActionEventArgs args)
    {
        try
        {
            await Manager.DisableAsync(args.CancellationToken);
        }
        catch (Exception ex)
        {
            ShowError(VaultErrors.GetMessage(ex));
        }
    }

    private static string GetRemoveMessage(VaultSyncDevice device)
    {
        var key = device switch
        {
            { Problem: not null } => "vaultSyncConfirmRemoveUnread",
            { FormerFolder: not null } => "vaultSyncConfirmRemoveLate",
            _ => "vaultSyncConfirmRemove"
        };
        return key.Translate(device.FileName);
    }

    /// <summary>
    /// Remove a device that is no longer used, once confirmed.
    /// </summary>
    /// <param name="device">The device.</param>
    /// <param name="args">The action arguments.</param>
    private async Task RemoveDeviceAsync(VaultSyncDevice device, ActionEventArgs args)
    {
        _busy = true;
        try
        {
            await Manager.RemoveDeviceAsync(device, args.CancellationToken);
            ShowSuccess("#vaultSyncRemoved");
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

    private Task SynchronizeAsync(ActionEventArgs args)
    {
        return Manager.SynchronizeAsync();
    }

    private void StartChange(ActionEventArgs args)
    {
        _form.User = Manager.Settings?.User ?? string.Empty;
        _changingAccount = true;
    }

    private void CancelChange(ActionEventArgs args)
    {
        _form.Password = string.Empty;
        _changingAccount = false;
    }

    #endregion

    #region nested types

    private sealed class PassphraseForm
    {
        [Required(ErrorMessage = "#vaultRequired")]
        public string Passphrase { get; set; } = string.Empty;
    }

    private sealed class SyncForm
    {
        [Required(ErrorMessage = "#vaultRequired")]
        public string DeviceName { get; set; } = string.Empty;
        [Required(ErrorMessage = "#vaultRequired")]
        public string User { get; set; } = string.Empty;
        [Required(ErrorMessage = "#vaultRequired")]
        public string Password { get; set; } = string.Empty;
    }

    #endregion

}

using Microsoft.AspNetCore.Components.Forms;
using System.ComponentModel.DataAnnotations;
using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Change of the passphrase of the vault; only shown while the vault is unlocked.
/// </summary>
public partial class VaultPassphraseDialog : LgComponentBase
{

    #region fields

    private readonly PassphraseForm _form = new();
    private bool _busy;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the synchronisation of this device, which follows the change.
    /// </summary>
    [Inject]
    public VaultSyncManager SyncManager { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked when the dialog is closed.
    /// </summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    #endregion

    #region methods

    /// <summary>
    /// Change the passphrase, then close the dialog.
    /// </summary>
    /// <param name="editContext">The form context.</param>
    private async Task ChangeAsync(EditContext editContext)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await SyncManager.ChangePassphraseAsync(_form.Current, _form.Passphrase);
            ShowSuccess("#vaultPassphraseChanged");
            await OnClose.InvokeAsync();
        }
        catch (VaultException ex) when (ex.Code == VaultErrorCode.DecryptionFailed)
        {
            ShowError("#vaultCurrentPassphraseWrong");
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

    #region nested types

    private sealed class PassphraseForm : IValidatableObject
    {
        [Required(ErrorMessage = "#vaultRequired")]
        public string Current { get; set; } = string.Empty;
        [Required(ErrorMessage = "#vaultRequired")]
        public string Passphrase { get; set; } = string.Empty;
        [Required(ErrorMessage = "#vaultRequired")]
        public string Confirmation { get; set; } = string.Empty;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (!VaultPassphrasePolicy.IsLongEnough(Passphrase))
            {
                yield return new ValidationResult("vaultErrorPassphraseTooShort".Translate(VaultPassphrasePolicy.MinimumLength), [nameof(Passphrase)]);
            }
            else if (Passphrase == Current)
            {
                yield return new ValidationResult("#vaultPassphraseUnchanged", [nameof(Passphrase)]);
            }
            else if (Passphrase != Confirmation)
            {
                yield return new ValidationResult("#vaultPassphraseMismatch", [nameof(Confirmation)]);
            }
        }
    }

    #endregion

}

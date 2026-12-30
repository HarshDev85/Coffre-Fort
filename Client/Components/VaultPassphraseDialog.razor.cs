using Microsoft.AspNetCore.Components.Forms;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Change of the name of the user and of the passphrase of the vault; only shown while the vault is unlocked.
/// </summary>
public partial class VaultPassphraseDialog : LgComponentBase
{

    #region fields

    private readonly PassphraseForm _form = new();
    private bool _busy;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the vault, whose user is renamed.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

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
    /// Fill the form with the current name.
    /// </summary>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        _form.CurrentUserName = _form.UserName = VaultService.User?.Name ?? string.Empty;
    }

    /// <summary>
    /// Change the name, the passphrase or both, then close the dialog.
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
            await SyncManager.ChangeAsync(
                _form.Current,
                _form.IsRenamed ? VaultUser.Parse(_form.UserName) : null,
                _form.Passphrase.Length > 0 ? _form.Passphrase : null);
            ShowSuccess(_form.Passphrase.Length > 0 ? "#vaultPassphraseChanged" : "#vaultUserRenamed");
            await OnClose.InvokeAsync();
        }
        catch (VaultException ex) when (ex.Code == VaultErrorCode.DecryptionFailed)
        {
            ShowError("#vaultCurrentPassphraseWrong");
        }
        catch (VaultException ex) when (ex.Code == VaultErrorCode.RemoteUnreachable)
        {
            // Only a renaming needs the router
            ShowError("#vaultRenameNeedsRouter");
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
        // An emptied Lagoon field gives null instead of an empty text

        public string CurrentUserName { get; set; } = string.Empty;
        [AllowNull]
        public string UserName { get; set => field = value ?? string.Empty; } = string.Empty;
        [Required(ErrorMessage = "#vaultRequired")]
        public string Current { get; set; } = string.Empty;
        [AllowNull]
        public string Passphrase { get; set => field = value ?? string.Empty; } = string.Empty;
        [AllowNull]
        public string Confirmation { get; set => field = value ?? string.Empty; } = string.Empty;

        public bool IsRenamed => UserName.Trim() != CurrentUserName;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (VaultUser.Parse(UserName) is null)
            {
                yield return new ValidationResult("#vaultUserRequired", [nameof(UserName)]);
            }

            if (Passphrase.Length == 0 && Confirmation.Length == 0)
            {
                if (!IsRenamed)
                {
                    yield return new ValidationResult("#vaultNothingToChange", [nameof(Passphrase)]);
                }
            }
            else if (!VaultPassphrasePolicy.IsLongEnough(Passphrase))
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

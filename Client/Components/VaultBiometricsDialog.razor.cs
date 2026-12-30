using Microsoft.AspNetCore.Components.Forms;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Setting of the opening with biometrics on this device; only shown while the vault is unlocked, on a compatible device.
/// </summary>
public partial class VaultBiometricsDialog : LgComponentBase
{

    #region fields

    private readonly EnableForm _form = new();
    // Null until it is read
    private VaultBiometricsState? _state;
    private bool _busy;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the opening with biometrics.
    /// </summary>
    [Inject]
    public VaultBiometrics Biometrics { get; set; } = default!;

    /// <summary>
    /// Gets or sets the settings, for the delay shown to the user.
    /// </summary>
    [Inject]
    public VaultBiometricsOptions Options { get; set; } = default!;

    /// <summary>
    /// Gets or sets the vault, for its user.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked when the dialog is closed.
    /// </summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    #endregion

    #region methods

    /// <summary>
    /// Read whether biometrics are enabled for the user of the open vault.
    /// </summary>
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        try
        {
            if (VaultService.User is { } user)
            {
                _state = await Biometrics.GetStateAsync(user);
            }
        }
        catch (VaultException ex)
        {
            ShowError(VaultErrors.GetMessage(ex));
        }
    }

    /// <summary>
    /// Enable biometrics with the passphrase, then close the dialog.
    /// </summary>
    /// <param name="editContext">The form context.</param>
    private Task EnableAsync(EditContext editContext)
    {
        return ChangeAsync(() => Biometrics.EnableAsync(_form.Passphrase), "#vaultBiometricsEnabled");
    }

    private Task DisableAsync(ActionEventArgs args)
    {
        return ChangeAsync(() => VaultService.User is { } user ? Biometrics.DisableAsync(user) : Task.CompletedTask, "#vaultBiometricsDisabled");
    }

    private async Task ChangeAsync(Func<Task> change, string message)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await change();
            ShowSuccess(message);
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

    private sealed class EnableForm
    {
        // An emptied Lagoon field gives null instead of an empty text
        [AllowNull]
        [Required(ErrorMessage = "#vaultRequired")]
        public string Passphrase { get; set => field = value ?? string.Empty; } = string.Empty;
    }

    #endregion

}

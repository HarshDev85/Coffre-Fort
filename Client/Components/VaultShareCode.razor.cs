using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// The code that two people compare to check the keys of one of them.
/// </summary>
public partial class VaultShareCode : LgComponentBase
{

    #region fields

    private ShareIdentity? _shownIdentity;
    private string? _code;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the exchange of copies.
    /// </summary>
    [Inject]
    public VaultSharing Sharing { get; set; } = default!;

    /// <summary>
    /// Gets or sets the identity to check.
    /// </summary>
    [Parameter, EditorRequired]
    public ShareIdentity Identity { get; set; } = default!;

    /// <summary>
    /// Gets or sets the label of the field that shows the code; without it, the code is shown alone, in large digits.
    /// </summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>
    /// Gets or sets the tooltip of the field.
    /// </summary>
    [Parameter]
    public string? Tooltip { get; set; }

    #endregion

    #region methods

    /// <summary>
    /// Compute the code, slow on purpose, only when the keys change.
    /// </summary>
    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync();
        if (_shownIdentity?.HasSameKeys(Identity) == true)
        {
            return;
        }

        var identity = Identity;
        _shownIdentity = identity;
        _code = null;
        try
        {
            var code = await Sharing.GetCodeAsync(identity);
            if (_shownIdentity == identity)
            {
                _code = code;
            }
        }
        catch (VaultException ex)
        {
            ShowError(VaultErrors.GetMessage(ex));
        }
    }

    #endregion

}

namespace Vault.Client.Components;

/// <summary>
/// Gauge and text showing the strength of a new passphrase, while it is typed.
/// </summary>
public partial class VaultPassphraseStrength : LgComponentBase
{

    /// <summary>
    /// Gets or sets the typed passphrase; nothing is shown while it is empty.
    /// </summary>
    [Parameter]
    public string Passphrase { get; set; } = string.Empty;

    private PassphraseStrength Strength => VaultPassphrasePolicy.Evaluate(Passphrase);

    /// <summary>
    /// Colour of the strength gauge.
    /// </summary>
    private Kind StrengthKind => Strength switch
    {
        PassphraseStrength.TooShort => Kind.Error,
        PassphraseStrength.Fair => Kind.Warning,
        _ => Kind.Success
    };

    /// <summary>
    /// CSS class of the strength text, coloured like the gauge.
    /// </summary>
    private string StrengthCssClass => Strength switch
    {
        PassphraseStrength.TooShort => "vault-strength-text text-danger",
        PassphraseStrength.Fair => "vault-strength-text text-warning",
        _ => "vault-strength-text text-success"
    };

    /// <summary>
    /// Translated text of the strength gauge.
    /// </summary>
    private string StrengthLabel => Strength switch
    {
        PassphraseStrength.TooShort => "vaultStrengthTooShort".Translate(VaultPassphrasePolicy.MinimumLength),
        PassphraseStrength.Fair => "vaultStrengthFair".Translate(),
        PassphraseStrength.Good => "vaultStrengthGood".Translate(),
        _ => "vaultStrengthStrong".Translate()
    };

}

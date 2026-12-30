using System.Globalization;

namespace Vault.Core;

/// <summary>
/// Strength of a master passphrase, as estimated by <see cref="VaultPassphrasePolicy.Evaluate"/>.
/// </summary>
public enum PassphraseStrength
{
    /// <summary>Shorter than <see cref="VaultPassphrasePolicy.MinimumLength"/>: refused when creating a vault.</summary>
    TooShort,

    /// <summary>Long enough, but short or made of a single kind of characters.</summary>
    Fair,

    /// <summary>Long enough and mixing several kinds of characters.</summary>
    Good,

    /// <summary>Long, or fairly long and mixing many kinds of characters.</summary>
    Strong
}

/// <summary>
/// Rules applied to the master passphrase when a vault is created.
/// </summary>
/// <remarks>
/// The strength is only a hint based on the length and the kinds of characters (lowercase, uppercase,
/// digits, others); it does not use any dictionary and never stores or logs the passphrase.
/// </remarks>
public static class VaultPassphrasePolicy
{

    /// <summary>
    /// Minimum number of characters of the master passphrase of a new vault.
    /// </summary>
    public const int MinimumLength = 6;

    /// <summary>
    /// Length from which a passphrase mixing <see cref="GoodKinds"/> kinds of characters is <see cref="PassphraseStrength.Good"/>.
    /// </summary>
    public const int GoodLength = MinimumLength + 2;

    /// <summary>
    /// Length from which a passphrase mixing <see cref="StrongKinds"/> kinds of characters is <see cref="PassphraseStrength.Strong"/>.
    /// </summary>
    public const int MixedStrongLength = MinimumLength + 4;

    /// <summary>
    /// Length from which a passphrase is <see cref="PassphraseStrength.Strong"/>, whatever its characters.
    /// </summary>
    public const int StrongLength = MinimumLength + 8;

    /// <summary>
    /// Kinds of characters (lowercase, uppercase, digits, others) needed for <see cref="PassphraseStrength.Good"/>.
    /// </summary>
    /// <remarks>Not derived from the length: it counts kinds of characters, between 1 and 4.</remarks>
    public const int GoodKinds = 2;

    /// <summary>
    /// Kinds of characters needed for <see cref="PassphraseStrength.Strong"/> below <see cref="StrongLength"/>.
    /// </summary>
    public const int StrongKinds = 3;

    /// <summary>
    /// Count the characters of a passphrase as the user sees them (an emoji or an accented letter counts once).
    /// </summary>
    /// <param name="passphrase">The passphrase.</param>
    /// <returns>The number of characters.</returns>
    public static int Length(string? passphrase)
    {
        return string.IsNullOrEmpty(passphrase) ? 0 : new StringInfo(passphrase).LengthInTextElements;
    }

    /// <summary>
    /// Indicate whether a passphrase is long enough to create a vault.
    /// </summary>
    /// <param name="passphrase">The passphrase.</param>
    /// <returns><c>true</c> when the passphrase has at least <see cref="MinimumLength"/> characters.</returns>
    public static bool IsLongEnough(string? passphrase)
    {
        return Length(passphrase) >= MinimumLength;
    }

    /// <summary>
    /// Estimate the strength of a passphrase.
    /// </summary>
    /// <param name="passphrase">The passphrase.</param>
    /// <returns>The estimated strength.</returns>
    public static PassphraseStrength Evaluate(string? passphrase)
    {
        var length = Length(passphrase);
        if (length < MinimumLength)
        {
            return PassphraseStrength.TooShort;
        }

        var kinds = CountCharacterKinds(passphrase!);
        if (length >= StrongLength || (length >= MixedStrongLength && kinds >= StrongKinds))
        {
            return PassphraseStrength.Strong;
        }

        return length >= GoodLength && kinds >= GoodKinds ? PassphraseStrength.Good : PassphraseStrength.Fair;
    }

    private static int CountCharacterKinds(string passphrase)
    {
        bool lower = false, upper = false, digit = false, other = false;
        foreach (var character in passphrase)
        {
            if (char.IsLower(character))
            {
                lower = true;
            }
            else if (char.IsUpper(character))
            {
                upper = true;
            }
            else if (char.IsDigit(character))
            {
                digit = true;
            }
            else
            {
                other = true;
            }
        }

        return (lower ? 1 : 0) + (upper ? 1 : 0) + (digit ? 1 : 0) + (other ? 1 : 0);
    }

}

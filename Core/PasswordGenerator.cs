using System.Security.Cryptography;

namespace Vault.Core;

/// <summary>
/// Rules of the generated passwords.
/// </summary>
public sealed class PasswordGeneratorOptions
{
    /// <summary>The number of characters used when the settings give none.</summary>
    public const int DefaultLength = 20;

    /// <summary>The lowest number of characters: one of each kind.</summary>
    public const int MinimumLength = 4;

    /// <summary>The highest number of characters.</summary>
    public const int MaximumLength = 128;

    /// <summary>The special characters used when the settings give none: accepted by most sites.</summary>
    public const string DefaultSymbols = "!#$%&*+-=?@_";

    /// <summary>Gets or sets the number of characters, brought back between <see cref="MinimumLength"/> and <see cref="MaximumLength"/>.</summary>
    public int Length { get; set; } = DefaultLength;

    /// <summary>Gets or sets whether lowercase letters are used.</summary>
    public bool Lowercase { get; set; } = true;

    /// <summary>Gets or sets whether uppercase letters are used.</summary>
    public bool Uppercase { get; set; } = true;

    /// <summary>Gets or sets whether digits are used.</summary>
    public bool Digits { get; set; } = true;

    /// <summary>Gets or sets the special characters used; empty for none.</summary>
    public string Symbols { get; set; } = DefaultSymbols;

    /// <summary>Gets or sets whether the letters and digits easily confused when read are left out (I, l, 1, O, o, 0).</summary>
    public bool AvoidSimilarCharacters { get; set; } = true;
}

/// <summary>
/// Generates random passwords, with the secure generator of the browser.
/// </summary>
/// <param name="options">The rules.</param>
public sealed class PasswordGenerator(PasswordGeneratorOptions options)
{
    private const string LowercaseLetters = "abcdefghijklmnopqrstuvwxyz";
    private const string UppercaseLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string DecimalDigits = "0123456789";
    private const string SimilarCharacters = "Il1Oo0";

    private readonly int _length = Math.Clamp(options.Length, PasswordGeneratorOptions.MinimumLength, PasswordGeneratorOptions.MaximumLength);

    private readonly IReadOnlyList<string> _kinds = GetKinds(options);

    /// <summary>
    /// Generate a password, with at least one character of each kind.
    /// </summary>
    /// <returns>The password.</returns>
    public string Generate()
    {
        var characters = string.Concat(_kinds).Distinct().ToArray();
        string password;
        do
        {
            // Drawn again as a whole when a kind is missing: every accepted password stays equally likely
            password = RandomNumberGenerator.GetString(characters, _length);
        }
        while (_kinds.Any(kind => password.IndexOfAny(kind.ToCharArray()) < 0));

        return password;
    }

    private static List<string> GetKinds(PasswordGeneratorOptions options)
    {
        var letters = new List<string>();
        if (options.Lowercase)
        {
            letters.Add(LowercaseLetters);
        }

        if (options.Uppercase)
        {
            letters.Add(UppercaseLetters);
        }

        if (options.Digits)
        {
            letters.Add(DecimalDigits);
        }

        if (letters.Count == 0)
        {
            // Special characters alone are few, and refused by many sites
            letters.AddRange([LowercaseLetters, UppercaseLetters, DecimalDigits]);
        }

        var kinds = letters
            .Select(kind => options.AvoidSimilarCharacters ? string.Concat(kind.Except(SimilarCharacters)) : kind)
            .ToList();
        // Characters of any keyboard only: no space nor accent
        var symbols = string.Concat(options.Symbols.Where(symbol => char.IsAscii(symbol) && (char.IsPunctuation(symbol) || char.IsSymbol(symbol))).Distinct());
        if (symbols.Length > 0)
        {
            kinds.Add(symbols);
        }

        return kinds;
    }
}

using System.Globalization;
using System.Text;

namespace Vault.Core;

/// <summary>
/// Simplifies a name typed by the user, so that it can be part of the name of a file or of a folder.
/// </summary>
internal static class SimpleName
{
    /// <summary>
    /// Keep the letters without their accents, the digits and the underscores; anything else becomes a hyphen.
    /// </summary>
    /// <param name="name">The typed name.</param>
    /// <returns>The simple name; empty when nothing can be kept.</returns>
    public static string Create(string name)
    {
        var simpleName = new StringBuilder();
        foreach (var character in name.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(character) || character == '_')
            {
                simpleName.Append(character);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark && simpleName.Length > 0 && simpleName[^1] != '-')
            {
                simpleName.Append('-');
            }
        }

        return simpleName.ToString().Trim('-');
    }
}

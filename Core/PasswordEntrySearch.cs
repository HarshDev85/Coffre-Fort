using System.Globalization;
using System.Text;

namespace Vault.Core;

/// <summary>
/// Search in the entries of the vault, ignoring case and accents.
/// </summary>
public static class PasswordEntrySearch
{
    /// <summary>
    /// Get the entries whose label, user name, web address or description contains the searched text; passwords are never searched.
    /// </summary>
    /// <param name="entries">The entries to filter.</param>
    /// <param name="query">The searched text; every entry is returned when it is empty.</param>
    /// <returns>The matching entries, in their original order.</returns>
    public static IReadOnlyList<PasswordEntry> Filter(IEnumerable<PasswordEntry> entries, string? query)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var normalizedQuery = Normalize(query);
        if (normalizedQuery.Length == 0)
        {
            return entries.ToArray();
        }

        return entries.Where(entry =>
                Contains(entry.Label, normalizedQuery) ||
                Contains(entry.Username, normalizedQuery) ||
                Contains(entry.Url, normalizedQuery) ||
                Contains(entry.Description, normalizedQuery))
            .ToArray();
    }

    private static bool Contains(string? value, string normalizedQuery)
    {
        return Normalize(value).Contains(normalizedQuery, StringComparison.Ordinal);
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is not UnicodeCategory.NonSpacingMark
                and not UnicodeCategory.SpacingCombiningMark
                and not UnicodeCategory.EnclosingMark)
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}

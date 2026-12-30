using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Vault.Core;

/// <summary>
/// A password entry of the vault, in clear text: it only exists in memory while the vault is unlocked.
/// </summary>
public sealed record PasswordEntry
{
    /// <summary>Gets the unique identifier of the entry.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the name of the entry, shown in the list.</summary>
    [Required]
    public required string Label { get; init; }

    /// <summary>Gets the user name or e-mail address used to sign in, if any.</summary>
    public string? Username { get; init; }

    /// <summary>Gets the password; it is never searched nor logged.</summary>
    [Required]
    public required string Password { get; init; }

    /// <summary>Gets the web address of the site, if any.</summary>
    public string? Url { get; init; }

    /// <summary>Gets the free notes of the entry, if any.</summary>
    public string? Description { get; init; }

    /// <summary>Gets the creation date (UTC).</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets the date of the last change (UTC).</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>
    /// Gets the dates of the replaced versions, without their content: they tell whether a version of another device
    /// is an old one or a change made at the same time. Set by the vault.
    /// </summary>
    public IReadOnlyList<DateTimeOffset> PreviousDates { get; init; } = [];

    /// <summary>
    /// Gets the versions changed on another device at the same time, the latest first. Set by the vault.
    /// </summary>
    public IReadOnlyList<PasswordEntryVersion> OtherVersions { get; init; } = [];

    /// <summary>
    /// Gets where the entry comes from when it was received from another user; <c>null</c> otherwise. Set by the vault.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShareOrigin? Origin { get; init; }

    /// <summary>
    /// Get the current version, followed by the ones of the other devices.
    /// </summary>
    /// <returns>The versions.</returns>
    public IEnumerable<PasswordEntryVersion> GetVersions()
    {
        return OtherVersions.Prepend(new PasswordEntryVersion(Label, Username, Password, Url, Description, UpdatedAt));
    }

    /// <summary>
    /// Get the dates of every version this entry has known, replaced or not.
    /// </summary>
    /// <returns>The dates, in order.</returns>
    internal IReadOnlyList<DateTimeOffset> GetKnownDates()
    {
        return [.. PreviousDates.Concat(GetVersions().Select(version => version.UpdatedAt)).Distinct().Order()];
    }
}

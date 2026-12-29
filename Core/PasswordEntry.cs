using System.ComponentModel.DataAnnotations;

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
}

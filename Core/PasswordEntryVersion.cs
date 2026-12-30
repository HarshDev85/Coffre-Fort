namespace Vault.Core;

/// <summary>
/// The content of an entry at a given date: used to keep a change made on another device at the same time.
/// </summary>
/// <param name="Label">The name of the entry.</param>
/// <param name="Username">The user name or e-mail address, if any.</param>
/// <param name="Password">The password; it is never searched nor logged.</param>
/// <param name="Url">The web address of the site, if any.</param>
/// <param name="Description">The free notes, if any.</param>
/// <param name="UpdatedAt">The date of this version (UTC).</param>
public sealed record PasswordEntryVersion(
    string Label,
    string? Username,
    string Password,
    string? Url,
    string? Description,
    DateTimeOffset UpdatedAt);

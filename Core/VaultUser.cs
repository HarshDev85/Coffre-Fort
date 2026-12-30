namespace Vault.Core;

/// <summary>
/// A user of the application, known by a first name. It selects a vault and is not an account: only the passphrase
/// protects the vault.
/// </summary>
/// <remarks>
/// Two names that only differ by case, accents or spaces around them are the same user (see <see cref="Id"/>).
/// </remarks>
public sealed record VaultUser
{
    /// <summary>The longest name accepted.</summary>
    public const int MaximumNameLength = 40;

    private VaultUser(string name, string id)
    {
        Name = name;
        Id = id;
    }

    /// <summary>Gets the name, as typed by the user.</summary>
    public string Name { get; }

    /// <summary>Gets the simplified name, which identifies the user: lowercase letters, digits, hyphens and underscores.</summary>
    public string Id { get; }

    /// <summary>
    /// Read the name typed by a user.
    /// </summary>
    /// <param name="name">The typed name.</param>
    /// <returns>The user; <c>null</c> when the name is too long, or has no letter nor digit that can be kept.</returns>
    public static VaultUser? Parse(string? name)
    {
        var typedName = name?.Trim() ?? string.Empty;
        var id = SimpleName.Create(typedName).ToLowerInvariant();
        return typedName.Length > MaximumNameLength || !id.Any(char.IsAsciiLetterOrDigit) ? null : new VaultUser(typedName, id);
    }

    /// <summary>
    /// Tell whether another object is the same user, whatever the way the name was typed.
    /// </summary>
    /// <param name="other">The other user.</param>
    /// <returns><c>true</c> when it is the same user.</returns>
    public bool Equals(VaultUser? other)
    {
        return other is not null && Id == other.Id;
    }

    /// <summary>
    /// Get the hash code of the user.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode()
    {
        return Id.GetHashCode(StringComparison.Ordinal);
    }
}

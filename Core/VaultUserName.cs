namespace Vault.Core;

/// <summary>
/// The name given to the user of a vault by a renaming. It is kept in the encrypted content, so that the other devices follow.
/// </summary>
/// <param name="Name">The name, as typed.</param>
/// <param name="ChangedAt">The date of the renaming, in UTC.</param>
internal sealed record VaultUserName(string Name, DateTimeOffset ChangedAt)
{
    /// <summary>
    /// Choose between the names known by two devices: the latest one, and always the same one whatever the order.
    /// </summary>
    /// <param name="first">The name known by a device; <c>null</c> when it knows no renaming.</param>
    /// <param name="second">The name known by the other device.</param>
    /// <returns>The name to keep.</returns>
    public static VaultUserName? GetLatest(VaultUserName? first, VaultUserName? second)
    {
        if (first is null || second is null)
        {
            return first ?? second;
        }

        var order = first.ChangedAt.CompareTo(second.ChangedAt);
        return (order != 0 ? order : string.CompareOrdinal(first.Name, second.Name)) >= 0 ? first : second;
    }
}

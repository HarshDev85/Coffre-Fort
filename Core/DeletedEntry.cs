namespace Vault.Core;

/// <summary>
/// The trace of a deleted entry, without its content: another device that still has the entry must not bring it back.
/// </summary>
/// <param name="Id">The identifier of the deleted entry.</param>
/// <param name="DeletedAt">The date of the deletion, in UTC; never before the last change of the entry.</param>
internal sealed record DeletedEntry(Guid Id, DateTimeOffset DeletedAt)
{
    /// <summary>Gets the dates of the versions known when the entry was deleted; empty in a file of version 2.</summary>
    public IReadOnlyList<DateTimeOffset> PreviousDates { get; init; } = [];

    /// <summary>
    /// Tell whether a version of the entry was known when it was deleted; a change made on another device was not.
    /// </summary>
    /// <param name="version">The version of the entry.</param>
    /// <returns><c>true</c> when the deletion also applies to this version.</returns>
    public bool Knows(PasswordEntryVersion version)
    {
        return PreviousDates.Count == 0 ? version.UpdatedAt <= DeletedAt : PreviousDates.Contains(version.UpdatedAt);
    }
}

namespace Vault.Core;

/// <summary>
/// The trace of a deleted entry, without its content: another device that still has the entry must not bring it back.
/// </summary>
/// <param name="Id">The identifier of the deleted entry.</param>
/// <param name="DeletedAt">The date of the deletion, in UTC; never before the last change of the entry.</param>
internal sealed record DeletedEntry(Guid Id, DateTimeOffset DeletedAt);

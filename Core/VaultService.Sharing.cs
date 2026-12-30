namespace Vault.Core;

/// <content>
/// The keys, the known people and the entries received from them.
/// </content>
public sealed partial class VaultService
{
    /// <summary>
    /// Gets the public identity of the user; <c>null</c> when the vault is locked, or before its first exchange.
    /// </summary>
    public ShareIdentity? ShareIdentity => IsUnlocked && ShareKeys is { } keys ? new ShareIdentity(_user!.Name, keys.EncryptionKey, keys.SigningKey) : null;

    /// <summary>Gets the keys of the user, if any.</summary>
    internal ShareKeys? ShareKeys => _content?.Sharing?.Keys;

    /// <summary>
    /// Tell what the user knows about an identity.
    /// </summary>
    /// <param name="identity">The identity.</param>
    /// <returns>The trust.</returns>
    /// <exception cref="VaultException">The vault is locked.</exception>
    public ShareTrust GetTrust(ShareIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        EnsureUnlocked();
        return _content!.Sharing?.GetTrust(identity) ?? ShareTrust.Unknown;
    }

    /// <summary>
    /// Get the entry that a received copy can update: one already accepted from the same entry of the same sender.
    /// </summary>
    /// <param name="share">The received copy.</param>
    /// <returns>The entry; <c>null</c> when there is none.</returns>
    /// <exception cref="VaultException">The vault is locked.</exception>
    public PasswordEntry? FindSharedEntry(ReceivedShare share)
    {
        ArgumentNullException.ThrowIfNull(share);
        EnsureUnlocked();
        return _content!.Entries
            .Where(entry => entry.Origin is { } origin && origin.SenderKey == share.Sender.SigningKey && origin.EntryId == share.EntryId)
            .MaxBy(entry => entry.UpdatedAt);
    }

    /// <summary>
    /// Keep an identity: at the first exchange, or once its code was compared by the user.
    /// </summary>
    /// <param name="identity">The identity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The vault is locked or cannot be stored: nothing is changed.</exception>
    public async Task ConfirmIdentityAsync(ShareIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        var state = new VaultShareState(null, [new ConfirmedIdentity(identity, DateTimeOffset.UtcNow)]);
        await SaveContentAsync(content => content with { Sharing = VaultShareState.Merge(content.Sharing, state) }, cancellationToken);
    }

    /// <summary>
    /// Get the keys of the user, created the first time.
    /// </summary>
    internal async Task<ShareKeys> EnsureShareKeysAsync(VaultUser user, Func<CancellationToken, Task<ShareKeys>> createKeys, CancellationToken cancellationToken)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureOpen(user);
        if (ShareKeys is { } existingKeys)
        {
            return existingKeys;
        }

        var keys = await createKeys(cancellationToken);
        EnsureOpen(user);
        await SaveContentAsync(content => content with { Sharing = new VaultShareState(keys, content.Sharing?.Confirmed ?? []) }, cancellationToken);
        return keys;
    }

    /// <summary>
    /// Tell whether a copy was already taken into account: accepted, or accepted then deleted.
    /// </summary>
    internal bool IsShareHandled(Guid shareId)
    {
        EnsureUnlocked();
        return _content!.Entries.Any(entry => entry.Id == shareId || entry.Origin?.ShareIds.Contains(shareId) == true) ||
            _content.Deleted.Any(deletion => deletion.Id == shareId);
    }

    /// <summary>
    /// Add the entry of a received copy, or update the one that already comes from the same entry of the sender.
    /// </summary>
    /// <param name="share">The received copy.</param>
    /// <param name="updatedEntryId">The entry to update, which keeps its name; <c>null</c> to add one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier of the entry.</returns>
    internal async Task<Guid> AcceptShareAsync(ReceivedShare share, Guid? updatedEntryId, CancellationToken cancellationToken)
    {
        using var turn = await EnterAsync(cancellationToken);
        EnsureUnlocked();
        if (GetTrust(share.Sender) is ShareTrust.Changed or ShareTrust.Renamed)
        {
            throw new InvalidOperationException("The code of the sender must be compared first.");
        }

        if (IsShareHandled(share.Id))
        {
            // Accepted on another device in the meantime
            return share.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var known = new VaultShareState(null, [new ConfirmedIdentity(share.Sender, now)]);
        var shareIds = share.Copies.Select(copy => copy.Id).Append(share.Id).Distinct();
        if (updatedEntryId is null)
        {
            // The identifier of the copy: the same copy accepted on two devices gives a single entry
            var added = new PasswordEntry
            {
                Id = share.Id,
                Label = share.Label,
                Username = share.Username,
                Password = share.Password,
                Url = share.Url,
                Description = share.Description,
                CreatedAt = now,
                UpdatedAt = now,
                Origin = new ShareOrigin(share.Sender.SigningKey, share.EntryId, [.. shareIds])
            };
            ValidateEntry(added);
            await SaveContentAsync(content => content with { Entries = [.. content.Entries, added], Sharing = VaultShareState.Merge(content.Sharing, known) }, cancellationToken);
            return added.Id;
        }

        var previous = Find(updatedEntryId.Value) ?? throw new VaultException(VaultErrorCode.EntryNotFound);
        var updated = previous with
        {
            Username = share.Username,
            Password = share.Password,
            Url = share.Url,
            // Nothing says that the sender has no notes: the ones of the user are kept
            Description = share.Description ?? previous.Description,
            UpdatedAt = GetDateAfter(previous.UpdatedAt),
            PreviousDates = [.. previous.PreviousDates, previous.UpdatedAt],
            Origin = previous.Origin! with { ShareIds = [.. previous.Origin.ShareIds.Union(shareIds)] }
        };
        ValidateEntry(updated);
        await SaveContentAsync(content => content with { Entries = [.. content.Entries.Select(entry => entry.Id == updated.Id ? updated : entry)] }, cancellationToken);
        return updated.Id;
    }

    /// <summary>
    /// Replace the content and store the vault; the previous content comes back when it cannot be stored.
    /// </summary>
    private async Task SaveContentAsync(Func<VaultPayload, VaultPayload> change, CancellationToken cancellationToken)
    {
        var previous = _content!;
        var changed = change(previous);
        _content = changed;
        await SaveChangesAsync(
            () =>
            {
                // Not when the vault was locked in the meantime
                if (_content == changed)
                {
                    _content = previous;
                }
            },
            cancellationToken);
        StateChanged?.Invoke();
    }
}

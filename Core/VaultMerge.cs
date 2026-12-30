namespace Vault.Core;

/// <summary>
/// Merges the contents of the vault of two devices, entry by entry.
/// </summary>
/// <remarks>
/// A version is only dropped when the other device had it and replaced or deleted it: the dates of the clocks never
/// decide that, they only choose which one of several simultaneous versions is shown first. The devices get the same
/// result whatever the order and the number of the merges.
/// </remarks>
internal static class VaultMerge
{
    /// <summary>
    /// Merge two contents, which are not changed.
    /// </summary>
    /// <param name="local">The content of this device; its order is kept.</param>
    /// <param name="remote">The content of the other device.</param>
    /// <returns>The merged content.</returns>
    public static VaultPayload Merge(VaultPayload local, VaultPayload remote)
    {
        var result = VaultPayload.CreateEmpty() with
        {
            User = VaultUserName.GetLatest(local.User, remote.User),
            Sharing = VaultShareState.Merge(local.Sharing, remote.Sharing)
        };
        var entries = local.Entries.Concat(remote.Entries).ToLookup(entry => entry.Id);
        var deleted = local.Deleted.Concat(remote.Deleted).ToLookup(deletion => deletion.Id);
        foreach (var id in entries.Select(group => group.Key).Union(deleted.Select(group => group.Key)))
        {
            // Each list holds one item per device at most
            var entry = entries[id].Any() ? entries[id].Aggregate(MergeEntries) : null;
            var deletion = deleted[id].Any() ? deleted[id].Aggregate(MergeDeletions) : null;
            if (entry is not null && deletion is not null)
            {
                entry = ApplyDeletion(entry, deletion);
            }

            if (entry is not null)
            {
                result.Entries.Add(entry);
            }
            else
            {
                result.Deleted.Add(deletion!);
            }
        }

        return result;
    }

    private static PasswordEntry MergeEntries(PasswordEntry first, PasswordEntry second)
    {
        var allVersions = first.GetVersions().Union(second.GetVersions()).ToList();
        var versions = GetVersionsToKeep(first, second).Union(GetVersionsToKeep(second, first)).ToList();
        if (versions.Count == 0)
        {
            // Each one replaces the other: impossible unless a file was altered, nothing is dropped then
            versions = allVersions;
        }

        var createdAt = first.CreatedAt < second.CreatedAt ? first.CreatedAt : second.CreatedAt;
        return CreateEntry(first with { CreatedAt = createdAt, Origin = MergeOrigins(first.Origin, second.Origin) }, versions, allVersions, first.PreviousDates.Concat(second.PreviousDates));
    }

    private static ShareOrigin? MergeOrigins(ShareOrigin? first, ShareOrigin? second)
    {
        // An entry keeps the same origin for ever: only the copies already taken into account can differ
        return first is null || second is null ? first ?? second : first with { ShareIds = [.. first.ShareIds.Union(second.ShareIds)] };
    }

    /// <summary>
    /// Get the versions of an entry that the other device has too, or never had.
    /// </summary>
    private static IEnumerable<PasswordEntryVersion> GetVersionsToKeep(PasswordEntry entry, PasswordEntry other)
    {
        return entry.GetVersions().Where(version => other.GetVersions().Contains(version) || !other.PreviousDates.Contains(version.UpdatedAt));
    }

    /// <summary>
    /// Keep the changes that the deletion did not know, so that no password is lost.
    /// </summary>
    /// <returns>The entry; <c>null</c> when it stays deleted.</returns>
    private static PasswordEntry? ApplyDeletion(PasswordEntry entry, DeletedEntry deletion)
    {
        var versions = entry.GetVersions().Where(version => !deletion.Knows(version)).ToList();
        return versions.Count == 0 ? null : CreateEntry(entry, versions, entry.GetVersions(), entry.PreviousDates.Concat(deletion.PreviousDates));
    }

    private static DeletedEntry MergeDeletions(DeletedEntry first, DeletedEntry second)
    {
        var latest = first.DeletedAt > second.DeletedAt ? first : second;
        return latest with { PreviousDates = [.. first.PreviousDates.Union(second.PreviousDates).Order()] };
    }

    /// <summary>
    /// Create an entry from simultaneous versions: the latest one is the current one.
    /// </summary>
    /// <param name="entry">The entry that gives the identifier and the creation date.</param>
    /// <param name="versions">The versions to keep, at least one.</param>
    /// <param name="allVersions">The versions before the merge: the ones not kept are replaced.</param>
    /// <param name="previousDates">The dates of the versions already replaced.</param>
    private static PasswordEntry CreateEntry(
        PasswordEntry entry,
        IEnumerable<PasswordEntryVersion> versions,
        IEnumerable<PasswordEntryVersion> allVersions,
        IEnumerable<DateTimeOffset> previousDates)
    {
        // The same content typed on two devices is not worth two versions. The content also decides between equal
        // dates, so that every device chooses the same version.
        var kept = versions
            .OrderByDescending(version => version.UpdatedAt)
            .ThenBy(GetContent, StringComparer.Ordinal)
            .DistinctBy(GetContent)
            .ToList();
        var current = kept[0];
        return entry with
        {
            Label = current.Label,
            Username = current.Username,
            Password = current.Password,
            Url = current.Url,
            Description = current.Description,
            UpdatedAt = current.UpdatedAt,
            PreviousDates = [.. previousDates.Union(allVersions.Except(kept).Select(version => version.UpdatedAt)).Order()],
            OtherVersions = [.. kept.Skip(1)]
        };
    }

    private static string GetContent(PasswordEntryVersion version)
    {
        return string.Join('\0', version.Label, version.Username, version.Password, version.Url, version.Description);
    }
}

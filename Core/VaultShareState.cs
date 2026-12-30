namespace Vault.Core;

/// <summary>
/// A known identity: met at the first exchange, or whose code was compared by the user.
/// </summary>
/// <param name="Identity">The identity.</param>
/// <param name="ConfirmedAt">The date of the first exchange or of the comparison, in UTC.</param>
internal sealed record ConfirmedIdentity(ShareIdentity Identity, DateTimeOffset ConfirmedAt);

/// <summary>
/// What the vault keeps to share entries: the keys of its user and the people already known.
/// </summary>
/// <param name="Keys">The keys of the user; <c>null</c> until the first exchange.</param>
/// <param name="Confirmed">The confirmed identities, one per pair of keys.</param>
internal sealed record VaultShareState(ShareKeys? Keys, IReadOnlyList<ConfirmedIdentity> Confirmed)
{
    /// <summary>
    /// Merge what two devices know: they get the same result whatever the order.
    /// </summary>
    /// <param name="first">What a device knows, if anything; its order is kept.</param>
    /// <param name="second">What the other device knows, if anything.</param>
    /// <returns>The merged state.</returns>
    public static VaultShareState? Merge(VaultShareState? first, VaultShareState? second)
    {
        if (first is null || second is null)
        {
            return first ?? second;
        }

        // Two devices that created keys at the same time keep the oldest ones: the others were known for a moment only
        var keys = new[] { first.Keys, second.Keys }
            .OfType<ShareKeys>()
            .OrderBy(keys => keys.CreatedAt)
            .ThenBy(keys => keys.EncryptionKey, StringComparer.Ordinal)
            .FirstOrDefault();
        var confirmed = first.Confirmed.Concat(second.Confirmed)
            .GroupBy(item => (item.Identity.EncryptionKey, item.Identity.SigningKey))
            .Select(group => group.OrderByDescending(item => item.ConfirmedAt).ThenBy(item => item.Identity.Name, StringComparer.Ordinal).First());
        return new VaultShareState(keys, [.. confirmed]);
    }

    /// <summary>
    /// Tell what is known about an identity.
    /// </summary>
    /// <param name="identity">The identity.</param>
    /// <returns>The trust.</returns>
    public ShareTrust GetTrust(ShareIdentity identity)
    {
        var user = VaultUser.Parse(identity.Name);
        if (Confirmed.FirstOrDefault(item => item.Identity.HasSameKeys(identity)) is { } known)
        {
            return VaultUser.Parse(known.Identity.Name) == user ? ShareTrust.Confirmed : ShareTrust.Renamed;
        }

        return Confirmed.Any(item => VaultUser.Parse(item.Identity.Name) == user) ? ShareTrust.Changed : ShareTrust.Unknown;
    }

    /// <summary>
    /// Check a state read in a file.
    /// </summary>
    /// <returns><c>true</c> when it can be used.</returns>
    public bool IsValid()
    {
        return Confirmed is not null &&
            Confirmed.All(item => item?.Identity?.IsValid() == true) &&
            (Keys is null || (!string.IsNullOrEmpty(Keys.EncryptionPrivateKey) && !string.IsNullOrEmpty(Keys.SigningPrivateKey) &&
                new ShareIdentity("a", Keys.EncryptionKey, Keys.SigningKey).IsValid()));
    }
}

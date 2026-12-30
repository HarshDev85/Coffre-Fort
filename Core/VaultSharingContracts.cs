using System.Text.Json;

namespace Vault.Core;

/// <summary>
/// The public side of a user who shares entries: a name and the keys that only this user can answer for.
/// </summary>
/// <param name="Name">The first name, as typed.</param>
/// <param name="EncryptionKey">The public key that encrypts the copies for this user (P-256 point, in Base64).</param>
/// <param name="SigningKey">The public key that checks the copies sent by this user (P-256 point, in Base64).</param>
public sealed record ShareIdentity(string Name, string EncryptionKey, string SigningKey)
{
    private const int KeyLength = 65;
    private const byte UncompressedPoint = 4;
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Tell whether another identity has the same keys, whatever its name.
    /// </summary>
    /// <param name="other">The other identity.</param>
    /// <returns><c>true</c> when it is the same person.</returns>
    public bool HasSameKeys(ShareIdentity other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return EncryptionKey == other.EncryptionKey && SigningKey == other.SigningKey;
    }

    /// <summary>
    /// Write the identity for the other users.
    /// </summary>
    internal string Serialize()
    {
        return JsonSerializer.Serialize(this, _jsonOptions);
    }

    /// <summary>
    /// Read an identity written by another user.
    /// </summary>
    /// <returns>The identity; <c>null</c> when it is not a valid one.</returns>
    internal static ShareIdentity? Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ShareIdentity>(json, _jsonOptions) is { } identity && identity.IsValid() ? identity : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Check the name and the form of the keys; the encryption service checks that they are on the curve.
    /// </summary>
    internal bool IsValid()
    {
        return VaultUser.Parse(Name) is not null && IsKey(EncryptionKey) && IsKey(SigningKey);
    }

    private static bool IsKey(string? key)
    {
        Span<byte> bytes = stackalloc byte[KeyLength + 3];
        return key is not null && Convert.TryFromBase64String(key, bytes, out var length) && length == KeyLength && bytes[0] == UncompressedPoint;
    }
}

/// <summary>
/// The keys of a user, private ones included: they are only kept in the encrypted content of the vault.
/// </summary>
/// <param name="EncryptionKey">The public encryption key.</param>
/// <param name="EncryptionPrivateKey">The private encryption key (PKCS #8, in Base64).</param>
/// <param name="SigningKey">The public signing key.</param>
/// <param name="SigningPrivateKey">The private signing key (PKCS #8, in Base64).</param>
/// <param name="CreatedAt">The creation date, in UTC.</param>
public sealed record ShareKeys(string EncryptionKey, string EncryptionPrivateKey, string SigningKey, string SigningPrivateKey, DateTimeOffset CreatedAt);

/// <summary>
/// What the user already knows about an identity.
/// </summary>
public enum ShareTrust
{
    /// <summary>Kept at the first exchange, or after the comparison of the code, with these keys and this name.</summary>
    Confirmed,

    /// <summary>Never met: accepted without a question at the first exchange.</summary>
    Unknown,

    /// <summary>The name is known with other keys: a new vault, or somebody who pretends to be this person.</summary>
    Changed,

    /// <summary>The keys are known under another name: a renaming, or somebody known who takes the name of another person.</summary>
    Renamed
}

/// <summary>
/// Where an entry received from another user comes from, to recognize the next copy of the same entry.
/// </summary>
/// <param name="SenderKey">The public signing key of the sender.</param>
/// <param name="EntryId">The identifier of the entry in the vault of the sender.</param>
/// <param name="ShareIds">The identifiers of the copies already taken into account.</param>
public sealed record ShareOrigin(string SenderKey, Guid EntryId, IReadOnlyList<Guid> ShareIds);

/// <summary>
/// A copy of an entry received from another user, waiting for an answer. It holds the password in clear: only kept while the vault is open.
/// </summary>
/// <param name="Id">The identifier of the copy.</param>
/// <param name="SentAt">The date given by the sender.</param>
/// <param name="Sender">The sender, whose signature is checked; the trust in these keys must still be checked.</param>
/// <param name="EntryId">The identifier of the entry in the vault of the sender.</param>
/// <param name="Label">The name of the entry.</param>
/// <param name="Username">The user name, if any.</param>
/// <param name="Password">The password.</param>
/// <param name="Url">The web address, if any.</param>
/// <param name="Description">The notes; <c>null</c> when there are none, or when the sender kept them.</param>
public sealed record ReceivedShare(Guid Id, DateTimeOffset SentAt, ShareIdentity Sender, Guid EntryId, string Label, string? Username, string Password, string? Url, string? Description)
{
    /// <summary>Gets every waiting copy of this entry, the older ones included: they are answered together.</summary>
    internal IReadOnlyList<(Guid Id, string FileName)> Copies { get; init; } = [];
}

/// <summary>
/// What a user finds in the folder of the copies received.
/// </summary>
/// <param name="Shares">The copies that can be read, the latest first.</param>
/// <param name="UnreadableFiles">The names of the files that cannot be read: damaged, or meant for former keys.</param>
internal sealed record ShareInbox(IReadOnlyList<ReceivedShare> Shares, IReadOnlyList<string> UnreadableFiles);

/// <summary>
/// Encryption of the copies sent to another user.
/// </summary>
public interface IShareCrypto
{
    /// <summary>
    /// Create the keys of a user.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The keys.</returns>
    Task<ShareKeys> CreateKeysAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sign a content, then encrypt it for its recipient.
    /// </summary>
    /// <param name="content">The content, as JSON, which names its sender and its recipient.</param>
    /// <param name="sender">The keys of the sender.</param>
    /// <param name="recipientKey">The public encryption key of the recipient.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The file, as JSON.</returns>
    Task<string> SealAsync(string content, ShareKeys sender, string recipientKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open a file and check that it was signed by the sender named in its content.
    /// </summary>
    /// <param name="file">The file, as JSON.</param>
    /// <param name="recipient">The keys of the recipient.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The content, as JSON.</returns>
    /// <exception cref="VaultException">The file is invalid, altered, wrongly signed or meant for other keys.</exception>
    Task<string> OpenAsync(string file, ShareKeys recipient, CancellationToken cancellationToken = default);

    /// <summary>
    /// Get the code that two people compare to check the keys of one of them.
    /// </summary>
    /// <param name="identity">The identity to check.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Sixteen digits.</returns>
    Task<string> GetCodeAsync(ShareIdentity identity, CancellationToken cancellationToken = default);
}

using System.Security.Cryptography;
using System.Text.Json;

namespace Vault.Core;

/// <summary>
/// Sends copies of entries to the other users and receives theirs, through the remote folder.
/// </summary>
/// <remarks>
/// The folders cannot be the one of a user: a simplified name (see <see cref="VaultUser.Id"/>) never holds two hyphens in a row.
/// </remarks>
/// <param name="vault">The vault of this device.</param>
/// <param name="remote">The remote folder.</param>
/// <param name="crypto">The encryption of the copies.</param>
public sealed class VaultSharing(VaultService vault, IVaultRemote remote, IShareCrypto crypto)
{
    internal const string KeysFolder = "share--keys";
    // Under the limit of vaultSharing.js
    private const int MaximumFileLength = 200 * 1024;
    // Anyone who has the account can leave files: a large number of them must not block the exchange
    private const int MaximumFiles = 100;
    private const int ContentVersion = 1;
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Get the code that two people compare to check the keys of one of them.
    /// </summary>
    /// <param name="identity">The identity to check.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Sixteen digits, in groups of four.</returns>
    public async Task<string> GetCodeAsync(ShareIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return string.Join(' ', (await crypto.GetCodeAsync(identity, cancellationToken)).Chunk(4).Select(digits => new string(digits)));
    }

    /// <summary>
    /// Get the name of the folder of the copies sent to a user.
    /// </summary>
    internal static string GetInboxFolder(string userId)
    {
        return $"share--{userId}";
    }

    /// <summary>
    /// Publish the keys of the user, created the first time, then read the copies received.
    /// </summary>
    /// <param name="user">The user whose vault must be open.</param>
    /// <param name="formerFolders">The former names of the user: what was sent to them is moved.</param>
    /// <param name="credentials">The account of the remote folder.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The copies received.</returns>
    /// <exception cref="VaultException">The vault is locked, or the folder is unreachable.</exception>
    internal async Task<ShareInbox> SynchronizeAsync(VaultUser user, IReadOnlyList<string> formerFolders, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        var keys = await vault.EnsureShareKeysAsync(user, crypto.CreateKeysAsync, cancellationToken);
        await PublishAsync(user, credentials, cancellationToken);
        foreach (var formerId in formerFolders.Where(folder => folder.Length > 0 && folder != user.Id))
        {
            await LeaveNameAsync(user, formerId, keys, credentials, cancellationToken);
        }

        return await ReceiveAsync(user, keys, credentials, cancellationToken);
    }

    /// <summary>
    /// List the other users who can receive a copy.
    /// </summary>
    internal async Task<IReadOnlyList<ShareIdentity>> ListRecipientsAsync(VaultUser user, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        var identities = new List<ShareIdentity>();
        foreach (var fileName in await remote.ListAsync(KeysFolder, credentials, cancellationToken))
        {
            var id = Path.GetFileNameWithoutExtension(fileName);
            if (id != user.Id &&
                await remote.ReadAsync(KeysFolder, fileName, credentials, cancellationToken) is { } file &&
                ShareIdentity.Deserialize(file) is { } identity &&
                VaultUser.Parse(identity.Name)?.Id == id &&
                vault.ShareIdentity?.HasSameKeys(identity) != true)
            {
                identities.Add(identity);
            }
        }

        return [.. identities.OrderBy(identity => identity.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>
    /// Send a copy of an entry to another user, kept as known at the first exchange.
    /// </summary>
    internal async Task SendAsync(
        VaultUser user,
        ShareIdentity recipient,
        Guid entryId,
        bool includesDescription,
        VaultRemoteCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        if (vault.User != user || vault.ShareKeys is not { } keys || vault.ShareIdentity is not { } sender)
        {
            throw new VaultException(VaultErrorCode.Locked);
        }

        var trust = vault.GetTrust(recipient);
        if (trust is ShareTrust.Changed or ShareTrust.Renamed)
        {
            throw new InvalidOperationException("The code of the recipient must be compared first.");
        }

        var entry = vault.Find(entryId) ?? throw new VaultException(VaultErrorCode.EntryNotFound);
        var content = new ShareContent(
            ContentVersion,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            sender,
            recipient.EncryptionKey,
            entry.Id,
            entry.Label,
            entry.Username,
            entry.Password,
            entry.Url,
            includesDescription ? entry.Description : null);
        var file = await crypto.SealAsync(JsonSerializer.Serialize(content, _jsonOptions), keys, recipient.EncryptionKey, cancellationToken);
        if (file.Length > MaximumFileLength)
        {
            throw new VaultException(VaultErrorCode.ShareTooLarge);
        }

        var folder = GetInboxFolder(VaultUser.Parse(recipient.Name)!.Id);
        if (trust == ShareTrust.Unknown)
        {
            // From now on, other keys under this name give a warning
            await vault.ConfirmIdentityAsync(recipient, cancellationToken);
        }

        // Listing a folder creates it when it is missing
        await remote.ListAsync(folder, credentials, cancellationToken);
        await remote.WriteAsync(folder, $"{RandomNumberGenerator.GetHexString(32, lowercase: true)}.enc", file, credentials, cancellationToken);
    }

    /// <summary>
    /// Delete files received; the ones already gone are ignored.
    /// </summary>
    internal async Task RemoveAsync(VaultUser user, IEnumerable<string> fileNames, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        foreach (var fileName in fileNames)
        {
            await remote.DeleteAsync(GetInboxFolder(user.Id), fileName, credentials, cancellationToken);
        }
    }

    private async Task PublishAsync(VaultUser user, VaultRemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var identity = (vault.User == user ? vault.ShareIdentity : null) ?? throw new VaultException(VaultErrorCode.Locked);
        var (fileName, file) = (GetKeysFileName(user.Id), identity.Serialize());
        if (await remote.ReadAsync(KeysFolder, fileName, credentials, cancellationToken) != file)
        {
            await remote.ListAsync(KeysFolder, credentials, cancellationToken);
            await remote.WriteAsync(KeysFolder, fileName, file, credentials, cancellationToken);
        }
    }

    /// <summary>
    /// Withdraw the keys published under a former name, and move the copies sent to it. What belongs to somebody else who
    /// took the name since then is left.
    /// </summary>
    private async Task LeaveNameAsync(VaultUser user, string formerId, ShareKeys keys, VaultRemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var fileName = GetKeysFileName(formerId);
        if (await remote.ReadAsync(KeysFolder, fileName, credentials, cancellationToken) is { } published &&
            ShareIdentity.Deserialize(published)?.EncryptionKey == keys.EncryptionKey)
        {
            await remote.DeleteAsync(KeysFolder, fileName, credentials, cancellationToken);
        }

        var (formerFolder, folder) = (GetInboxFolder(formerId), GetInboxFolder(user.Id));
        foreach (var name in (await remote.ListAsync(formerFolder, credentials, cancellationToken)).Take(MaximumFiles))
        {
            if (await remote.ReadAsync(formerFolder, name, credentials, cancellationToken) is { } file && ReadRecipientKey(file) == keys.EncryptionKey)
            {
                await remote.ListAsync(folder, credentials, cancellationToken);
                await remote.WriteAsync(folder, name, file, credentials, cancellationToken);
                await remote.DeleteAsync(formerFolder, name, credentials, cancellationToken);
            }
        }

        await remote.DeleteEmptyFolderAsync(formerFolder, credentials, cancellationToken);
    }

    private async Task<ShareInbox> ReceiveAsync(VaultUser user, ShareKeys keys, VaultRemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var folder = GetInboxFolder(user.Id);
        var shares = new List<(ReceivedShare Share, string FileName)>();
        var unreadableFiles = new List<string>();
        foreach (var name in (await remote.ListAsync(folder, credentials, cancellationToken)).Take(MaximumFiles))
        {
            if (await remote.ReadAsync(folder, name, credentials, cancellationToken) is not { } file)
            {
                continue;
            }

            if (await OpenAsync(file, keys, cancellationToken) is not { } share)
            {
                unreadableFiles.Add(name);
            }
            else if (vault.User != user)
            {
                throw new VaultException(VaultErrorCode.Locked);
            }
            else if (vault.IsShareHandled(share.Id))
            {
                // Accepted on another device, or the deletion was interrupted
                await remote.DeleteAsync(folder, name, credentials, cancellationToken);
            }
            else
            {
                shares.Add((share, name));
            }
        }

        // The latest copy of an entry replaces the older ones, which would bring back a former password
        var latest = shares
            .GroupBy(item => (item.Share.Sender.SigningKey, item.Share.EntryId))
            .Select(group => group.MaxBy(item => item.Share.SentAt).Share with { Copies = [.. group.Select(item => (item.Share.Id, item.FileName))] })
            .OrderByDescending(share => share.SentAt);
        return new ShareInbox([.. latest], unreadableFiles);
    }

    private async Task<ReceivedShare?> OpenAsync(string file, ShareKeys keys, CancellationToken cancellationToken)
    {
        if (file.Length > MaximumFileLength)
        {
            return null;
        }

        try
        {
            var content = JsonSerializer.Deserialize<ShareContent>(await crypto.OpenAsync(file, keys, cancellationToken), _jsonOptions);
            // The recipient is signed too: a copy opened by its recipient cannot be sent to somebody else as if it came from the sender
            return content is { Version: ContentVersion, Sender: not null } &&
                content.RecipientKey == keys.EncryptionKey &&
                content.Sender.IsValid() &&
                content.Id != Guid.Empty &&
                content.EntryId != Guid.Empty &&
                !string.IsNullOrWhiteSpace(content.Label) &&
                !string.IsNullOrWhiteSpace(content.Password)
                    ? new ReceivedShare(content.Id, content.SentAt, content.Sender, content.EntryId, content.Label, content.Username, content.Password, content.Url, content.Description)
                    : null;
        }
        catch (Exception ex) when (ex is JsonException or VaultException { Code: not VaultErrorCode.CryptoUnavailable })
        {
            return null;
        }
    }

    private static string? ReadRecipientKey(string file)
    {
        try
        {
            using var document = JsonDocument.Parse(file);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("recipientKey", out var key) && key.ValueKind == JsonValueKind.String
                ? key.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string GetKeysFileName(string userId)
    {
        return $"{userId}.enc";
    }

    /// <summary>
    /// What the sender signs and encrypts; <c>vaultSharing.js</c> reads <c>sender.signingKey</c> in it.
    /// </summary>
    private sealed record ShareContent(
        int Version,
        Guid Id,
        DateTimeOffset SentAt,
        ShareIdentity Sender,
        string RecipientKey,
        Guid EntryId,
        string Label,
        string? Username,
        string Password,
        string? Url,
        string? Description);
}

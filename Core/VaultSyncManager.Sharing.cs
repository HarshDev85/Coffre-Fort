namespace Vault.Core;

/// <content>
/// The copies of entries sent to the other users and received from them, with the account of the synchronisation.
/// </content>
public sealed partial class VaultSyncManager
{
    /// <summary>Gets the copies received, waiting for an answer; empty when the vault is locked.</summary>
    public IReadOnlyList<ReceivedShare> Shares { get; private set; } = [];

    /// <summary>Gets the names of the files received that cannot be read.</summary>
    public IReadOnlyList<string> UnreadableShares { get; private set; } = [];

    /// <summary>Gets the reason why the copies could not be exchanged; <c>null</c> when they were. The vault itself is exchanged.</summary>
    public VaultErrorCode? SharingProblem { get; private set; }

    /// <summary>
    /// List the other users who can receive a copy.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identities; a changed or renamed one must be confirmed first (see <see cref="VaultService.GetTrust"/>).</returns>
    /// <exception cref="VaultException">The vault is locked, or the folder is unreachable.</exception>
    public async Task<IReadOnlyList<ShareIdentity>> ListRecipientsAsync(CancellationToken cancellationToken = default)
    {
        var user = GetUser();
        var (_, credentials) = await OpenSettingsAsync(user, cancellationToken);
        return await _sharing.ListRecipientsAsync(user, credentials, cancellationToken);
    }

    /// <summary>
    /// Send a copy of an entry, that only its recipient can open. It cannot be taken back.
    /// </summary>
    /// <param name="recipient">The recipient; a changed or renamed one must be confirmed first.</param>
    /// <param name="entryId">The identifier of the entry.</param>
    /// <param name="includesDescription">Indicates whether the notes are sent too.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The vault is locked, or the folder is unreachable: nothing is sent.</exception>
    public async Task ShareAsync(ShareIdentity recipient, Guid entryId, bool includesDescription, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        var user = GetUser();
        var (_, credentials) = await OpenSettingsAsync(user, cancellationToken);
        await _sharing.SendAsync(user, recipient, entryId, includesDescription, credentials, cancellationToken);
    }

    /// <summary>
    /// Accept a received copy; a changed or renamed sender must be confirmed first: the entry is stored, then the file is deleted.
    /// </summary>
    /// <param name="share">The copy, one of <see cref="Shares"/>.</param>
    /// <param name="updatedEntryId">The entry to update (see <see cref="VaultService.FindSharedEntry"/>); <c>null</c> to add a new one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier of the entry.</returns>
    /// <exception cref="VaultException">The vault is locked or cannot be stored: the copy still waits.</exception>
    public async Task<Guid> AcceptShareAsync(ReceivedShare share, Guid? updatedEntryId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(share);
        // The exchange that follows the storage deletes the file: nothing more is needed when the folder does not answer now
        var entryId = await _vault.AcceptShareAsync(share, updatedEntryId, cancellationToken);
        RemoveShare(share);
        return entryId;
    }

    /// <summary>
    /// Refuse a received copy: its file is deleted. The sender is not told.
    /// </summary>
    /// <param name="share">The copy, one of <see cref="Shares"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The folder is unreachable: the copy still waits.</exception>
    public async Task RefuseShareAsync(ReceivedShare share, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(share);
        await RemoveFilesAsync(share.Copies.Select(copy => copy.FileName), cancellationToken);
        RemoveShare(share);
        Request();
    }

    /// <summary>
    /// Delete the files received that cannot be read.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The folder is unreachable: the files are kept.</exception>
    public async Task RemoveUnreadableSharesAsync(CancellationToken cancellationToken = default)
    {
        await RemoveFilesAsync(UnreadableShares, cancellationToken);
        UnreadableShares = [];
        Changed?.Invoke();
        Request();
    }

    private async Task RemoveFilesAsync(IEnumerable<string> fileNames, CancellationToken cancellationToken)
    {
        var user = GetUser();
        var (_, credentials) = await OpenSettingsAsync(user, cancellationToken);
        await _sharing.RemoveAsync(user, fileNames, credentials, cancellationToken);
    }

    /// <summary>
    /// Exchange the keys and the copies. A failure does not make the one of the vault fail: it is kept in <see cref="SharingProblem"/>.
    /// </summary>
    /// <returns><c>false</c> when it failed: the former folders are still needed.</returns>
    private async Task<bool> ExchangeSharesAsync(VaultUser user, IReadOnlyList<string> formerFolders, VaultRemoteCredentials credentials)
    {
        try
        {
            var inbox = await _sharing.SynchronizeAsync(user, formerFolders, credentials);
            EnsureOpen(user);
            if (Settings is null)
            {
                // Disabled during the exchange
                return true;
            }

            // One of them may have been accepted during the exchange
            Shares = [.. inbox.Shares.Where(share => !_vault.IsShareHandled(share.Id))];
            UnreadableShares = inbox.UnreadableFiles;
            SharingProblem = null;
            return true;
        }
        catch (VaultException ex) when (ex.Code != VaultErrorCode.Locked)
        {
            SharingProblem = ex.Code;
            return false;
        }
    }

    private void RemoveShare(ReceivedShare share)
    {
        Shares = [.. Shares.Where(other => other.Id != share.Id)];
        Changed?.Invoke();
    }

    /// <summary>
    /// Forget the copies received: they hold passwords in clear.
    /// </summary>
    private void ClearShares()
    {
        Shares = [];
        UnreadableShares = [];
        SharingProblem = null;
    }
}

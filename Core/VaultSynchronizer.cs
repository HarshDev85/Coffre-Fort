using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vault.Core;

/// <summary>
/// The account of the remote folder. It only gives access to encrypted files, never to their content.
/// </summary>
/// <param name="User">The name of the account.</param>
/// <param name="Password">The password of the account.</param>
public sealed record VaultRemoteCredentials(string User, string Password)
{
    /// <summary>
    /// Describe the account without its password: a record would write it.
    /// </summary>
    /// <returns>The name of the type.</returns>
    public override string ToString()
    {
        return nameof(VaultRemoteCredentials);
    }
}

/// <summary>
/// Another device, known by its file in the remote folder.
/// </summary>
/// <param name="FileName">The name of the file.</param>
/// <param name="UpdatedAt">The date of the last save of this device (UTC), if it can be read.</param>
/// <param name="Problem">
/// The reason why the file could not be merged, e.g. <see cref="VaultErrorCode.DecryptionFailed"/> when the passphrase was
/// changed on that device; <c>null</c> when it is merged.
/// </param>
/// <param name="FormerFolder">The folder where the file still is, when the device did not follow a renaming yet; otherwise <c>null</c>.</param>
public sealed record VaultSyncDevice(string FileName, DateTimeOffset? UpdatedAt, VaultErrorCode? Problem, string? FormerFolder = null);

/// <summary>
/// Remote storage shared by the devices: a folder per user holds one encrypted file per device.
/// </summary>
public interface IVaultRemote
{
    /// <summary>
    /// List the encrypted files of a folder, created when it does not exist yet.
    /// </summary>
    /// <param name="folder">The simplified name of the user, whose folder it is; empty for the main folder, used before the application had users.</param>
    /// <param name="credentials">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names of the files.</returns>
    /// <exception cref="VaultException">The folder is unreachable, or refuses the account.</exception>
    Task<IReadOnlyList<string>> ListAsync(string folder, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read an encrypted file.
    /// </summary>
    /// <param name="folder">The simplified name of the user, whose folder it is; empty for the main folder, used before the application had users.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="credentials">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted vault; <c>null</c> when the file is gone.</returns>
    /// <exception cref="VaultException">The folder is unreachable, or refuses the account.</exception>
    Task<string?> ReadAsync(string folder, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default);

    /// <summary>
    /// Write an encrypted file, replacing the previous one.
    /// </summary>
    /// <param name="folder">The simplified name of the user, whose folder it is; empty for the main folder, used before the application had users.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="encryptedFileJson">The encrypted vault.</param>
    /// <param name="credentials">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The folder is unreachable, or refuses the account.</exception>
    Task WriteAsync(string folder, string fileName, string encryptedFileJson, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete an encrypted file; nothing happens when it is already gone.
    /// </summary>
    /// <param name="folder">The simplified name of the user, whose folder it is; empty for the main folder, used before the application had users.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="credentials">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The folder is unreachable, or refuses the account.</exception>
    Task DeleteAsync(string folder, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete the folder of a user when it holds nothing at all; otherwise, or when it is already gone, nothing happens.
    /// </summary>
    /// <param name="folder">The simplified name of the user, whose folder it is; never the main folder.</param>
    /// <param name="credentials">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The folder is unreachable, or refuses the account.</exception>
    Task DeleteEmptyFolderAsync(string folder, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default);
}

/// <summary>
/// Exchanges the vault with the other devices: merges their files, then writes the file of this device, and only this one.
/// The file of another device is only deleted when the user asks for it.
/// </summary>
/// <param name="vault">The vault of this device.</param>
/// <param name="remote">The remote folder.</param>
public sealed partial class VaultSynchronizer(VaultService vault, IVaultRemote remote)
{
    private const int MaximumAttempts = 3;
    private readonly SemaphoreSlim _turn = new(1);

    /// <summary>
    /// Tell whether a name can be given to the file of a device.
    /// </summary>
    /// <param name="fileName">The name of the file.</param>
    /// <returns><c>true</c> for letters, digits, hyphens and underscores followed by <c>.enc</c>.</returns>
    public static bool IsValidFileName(string? fileName)
    {
        return fileName is not null && FileNamePattern().IsMatch(fileName);
    }

    /// <summary>
    /// Merge the files of all the devices into the vault, then write the file of this device when it is not up to date.
    /// </summary>
    /// <remarks>
    /// Nothing is lost when it stops halfway: the vault of this device is complete and stored after each file, and the
    /// next call carries on.
    /// </remarks>
    /// <param name="user">The user whose vault is exchanged: nothing more is done once another one is open.</param>
    /// <param name="fileName">The name of the file of this device.</param>
    /// <param name="credentials">The account of the remote folder.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The other devices.</returns>
    /// <exception cref="VaultException">
    /// The vault is locked, the folder is unreachable or refuses the account; or the file of this device was written by a newer
    /// application (<see cref="VaultErrorCode.NewerContent"/>): it is not replaced.
    /// </exception>
    public async Task<IReadOnlyList<VaultSyncDevice>> SynchronizeAsync(VaultUser user, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(credentials);
        if (!IsValidFileName(fileName))
        {
            throw new ArgumentException("Invalid file name.", nameof(fileName));
        }

        await _turn.WaitAsync(cancellationToken);
        try
        {
            var devices = new List<VaultSyncDevice>();
            string? ownFile = null;
            foreach (var name in await remote.ListAsync(user.Id, credentials, cancellationToken))
            {
                var file = await remote.ReadAsync(user.Id, name, credentials, cancellationToken);
                // The file of this device is merged too: it may hold more than a vault restored from an old backup
                var isOwn = string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase);
                if (isOwn)
                {
                    ownFile = file;
                }

                if (file is null)
                {
                    continue;
                }

                var problem = await MergeAsync(user, file, cancellationToken);
                if (!isOwn)
                {
                    devices.Add(new VaultSyncDevice(name, ReadDate(file), problem));
                }
                else if (problem is VaultErrorCode.NewerContent)
                {
                    // Any other unreadable file of this device (interrupted write, former passphrase) is replaced below
                    throw new VaultException(VaultErrorCode.NewerContent);
                }
            }

            var storedFile = vault.GetStoredFile(user);
            if (storedFile != ownFile)
            {
                await remote.WriteAsync(user.Id, fileName, storedFile, credentials, cancellationToken);
            }

            return devices;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Exchange the vault with the devices that did not follow a renaming yet, then leave the former folders that no device uses.
    /// To be called once the file of this device is in the folder of the user.
    /// </summary>
    /// <remarks>
    /// While another device still has its only file in a former folder, the file of this device is kept up to date there: the
    /// other one reads the new name in it. The last device that leaves a former folder deletes it, unless it holds something else.
    /// </remarks>
    /// <param name="user">The user whose vault is open.</param>
    /// <param name="formerFolders">The former folders (see <see cref="VaultSyncSettings.FormerFolders"/>).</param>
    /// <param name="fileName">The name of the file of this device.</param>
    /// <param name="credentials">The account of the remote folder.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The late devices; the folders that hold none of them are left.</returns>
    /// <exception cref="VaultException">The folder is unreachable, or a file of this device was written by a newer application: it is kept.</exception>
    public async Task<IReadOnlyList<VaultSyncDevice>> SynchronizeFormerFoldersAsync(
        VaultUser user,
        IReadOnlyList<string> formerFolders,
        string fileName,
        VaultRemoteCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(formerFolders);
        await _turn.WaitAsync(cancellationToken);
        try
        {
            var devices = new List<VaultSyncDevice>();
            // A device that also has a file in a later folder followed the renaming: it deletes the former one itself
            var knownFiles = new HashSet<string>(await remote.ListAsync(user.Id, credentials, cancellationToken), StringComparer.OrdinalIgnoreCase) { fileName };
            foreach (var folder in formerFolders.Reverse())
            {
                // In the main folder, a device not updated yet knows neither the users nor this content: nothing to tell it
                var names = folder.Length == 0 ? [] : await remote.ListAsync(folder, credentials, cancellationToken);
                var isUsed = false;
                foreach (var name in names.Where(knownFiles.Add))
                {
                    if (await remote.ReadAsync(folder, name, credentials, cancellationToken) is { } file)
                    {
                        isUsed = true;
                        devices.Add(new VaultSyncDevice(name, ReadDate(file), await MergeAsync(user, file, cancellationToken), folder));
                    }
                }

                await UpdateFormerFileAsync(user, folder, fileName, isUsed, credentials, cancellationToken);
                if (!isUsed && folder.Length > 0 && folder != user.Id)
                {
                    await remote.DeleteEmptyFolderAsync(folder, credentials, cancellationToken);
                }
            }

            return devices;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Delete the file of a device that is no longer used, after a last merge. When the device is still used, its file comes back with its next exchange.
    /// </summary>
    /// <param name="user">The user whose vault is open.</param>
    /// <param name="folder">The folder of the file: the one of the user, or a former one.</param>
    /// <param name="fileName">The name of the file, not the one of this device.</param>
    /// <param name="acceptsLoss">Indicates whether the user accepts to lose what a file that cannot be read holds.</param>
    /// <param name="credentials">The account of the remote folder.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The file cannot be read and <paramref name="acceptsLoss"/> is <c>false</c>, or the folder is unreachable: the file is kept.</exception>
    public async Task RemoveAsync(VaultUser user, string folder, string fileName, bool acceptsLoss, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            if (await remote.ReadAsync(folder, fileName, credentials, cancellationToken) is { } file &&
                await MergeAsync(user, file, cancellationToken) is { } problem && !acceptsLoss)
            {
                throw new VaultException(problem);
            }

            await remote.DeleteAsync(folder, fileName, credentials, cancellationToken);
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Update the file of this device in a former folder when it is still used, or delete it after a last merge.
    /// </summary>
    private async Task UpdateFormerFileAsync(VaultUser user, string folder, string fileName, bool isUsed, VaultRemoteCredentials credentials, CancellationToken cancellationToken)
    {
        var file = await remote.ReadAsync(folder, fileName, credentials, cancellationToken);
        // It may hold more than a vault restored from an old backup; any other unreadable file is only an old copy of this vault
        if (file is not null && await MergeAsync(user, file, cancellationToken) is VaultErrorCode.NewerContent)
        {
            throw new VaultException(VaultErrorCode.NewerContent);
        }

        if (!isUsed && file is not null)
        {
            await remote.DeleteAsync(folder, fileName, credentials, cancellationToken);
        }
        else if (isUsed && vault.GetStoredFile(user) is var storedFile && storedFile != file)
        {
            await remote.WriteAsync(folder, fileName, storedFile, credentials, cancellationToken);
        }
    }

    /// <summary>
    /// Read the date of an encrypted file, without decrypting it: only shown to recognize a device.
    /// </summary>
    private static DateTimeOffset? ReadDate(string file)
    {
        try
        {
            using var document = JsonDocument.Parse(file);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("updatedAt", out var date) &&
                date.ValueKind == JsonValueKind.String && date.TryGetDateTimeOffset(out var value)
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Merge a file; when the vault was changed in another tab, it was reloaded: the merge is done again.
    /// </summary>
    /// <returns>The reason why the file cannot be read; <c>null</c> when it is merged.</returns>
    private async Task<VaultErrorCode?> MergeAsync(VaultUser user, string file, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await vault.MergeAsync(user, file, cancellationToken);
                return null;
            }
            catch (VaultException ex) when (ex.Code is VaultErrorCode.InvalidFile or VaultErrorCode.UnsupportedFormat
                or VaultErrorCode.DecryptionFailed or VaultErrorCode.InvalidContent or VaultErrorCode.NewerContent)
            {
                return ex.Code;
            }
            catch (VaultException ex) when (ex.Code == VaultErrorCode.ModifiedElsewhere && attempt < MaximumAttempts && vault.IsUnlocked)
            {
                // Tried again with the reloaded vault
            }
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\.enc\z", RegexOptions.CultureInvariant)]
    private static partial Regex FileNamePattern();
}

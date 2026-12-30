using System.Security.Cryptography;

namespace Vault.Core;

/// <summary>
/// The synchronisation settings of a user on this device. They stay on it: neither the vault nor its backups hold them.
/// </summary>
/// <param name="FileName">The name of the file of this device in the remote folder; it never changes.</param>
/// <param name="User">The account of the remote folder.</param>
/// <param name="ProtectedPassword">The password of the account, encrypted with the key of the vault (see <see cref="VaultService.ProtectAsync"/>).</param>
/// <param name="FormerFolders">
/// The remote folders this device used before, the latest one last, where its file is still needed or must still be deleted.
/// An empty name is the main folder, used before the application had users; <c>null</c> when there is none.
/// </param>
public sealed record VaultSyncSettings(string FileName, string User, string ProtectedPassword, IReadOnlyList<string>? FormerFolders = null)
{
    private const int MaximumNameLength = 40;

    /// <summary>
    /// Create the name of the file of a device: its name, limited to simple characters, and a short random code that
    /// tells apart two devices with the same name.
    /// </summary>
    /// <param name="deviceName">The name typed by the user.</param>
    /// <returns>The name of the file, e.g. <c>PC-bureau-7f3a.enc</c>.</returns>
    public static string CreateFileName(string deviceName)
    {
        ArgumentNullException.ThrowIfNull(deviceName);
        var simpleName = SimpleName.Create(deviceName);
        simpleName = simpleName[..Math.Min(simpleName.Length, MaximumNameLength)].Trim('-');
        return $"{(simpleName.Length == 0 ? "Appareil" : simpleName)}-{RandomNumberGenerator.GetHexString(4, lowercase: true)}.enc";
    }
}

/// <summary>
/// Local storage of the synchronisation settings.
/// </summary>
public interface IVaultSyncSettingsStorage
{
    /// <summary>
    /// Read the settings.
    /// </summary>
    /// <param name="user">The user of the vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings; <c>null</c> when the synchronisation is disabled on this device.</returns>
    Task<VaultSyncSettings?> LoadSettingsAsync(VaultUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store the settings.
    /// </summary>
    /// <param name="user">The user of the vault.</param>
    /// <param name="settings">The settings; <c>null</c> to disable the synchronisation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task SaveSettingsAsync(VaultUser user, VaultSyncSettings? settings, CancellationToken cancellationToken = default);
}

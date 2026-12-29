using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Vault.Core;

/// <summary>
/// The synchronisation settings of this device. They stay on it: neither the vault nor its backups hold them.
/// </summary>
/// <param name="FileName">The name of the file of this device in the remote folder; it never changes.</param>
/// <param name="User">The account of the remote folder.</param>
/// <param name="ProtectedPassword">The password of the account, encrypted with the key of the vault (see <see cref="VaultService.ProtectAsync"/>).</param>
public sealed record VaultSyncSettings(string FileName, string User, string ProtectedPassword)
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
        var name = new StringBuilder();
        foreach (var character in deviceName.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(character) || character == '_')
            {
                name.Append(character);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark && name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }

        name.Length = Math.Min(name.Length, MaximumNameLength);
        var simpleName = name.ToString().Trim('-');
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
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings; <c>null</c> when the synchronisation is disabled on this device.</returns>
    Task<VaultSyncSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Store the settings.
    /// </summary>
    /// <param name="settings">The settings; <c>null</c> to disable the synchronisation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task SaveSettingsAsync(VaultSyncSettings? settings, CancellationToken cancellationToken = default);
}

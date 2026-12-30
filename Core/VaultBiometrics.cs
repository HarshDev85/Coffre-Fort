namespace Vault.Core;

/// <summary>
/// Settings of the opening with biometrics.
/// </summary>
public sealed class VaultBiometricsOptions
{
    /// <summary>The number of days used when the settings give none.</summary>
    public const int DefaultPassphraseDays = 14;

    /// <summary>Gets or sets the time after which the passphrase must be typed again, so that it is not forgotten; zero never asks for it.</summary>
    public TimeSpan PassphraseInterval { get; set; } = TimeSpan.FromDays(DefaultPassphraseDays);
}

/// <summary>
/// What biometrics can do for a user on this device.
/// </summary>
public enum VaultBiometricsState
{
    /// <summary>The device or the browser is not compatible.</summary>
    Unavailable,

    /// <summary>The user did not enable it, or the passphrase changed since.</summary>
    Disabled,

    /// <summary>It is enabled, but the passphrase must be typed this time.</summary>
    PassphraseRequired,

    /// <summary>It can open the vault.</summary>
    Ready
}

/// <summary>
/// The key of a vault, encrypted with a secret that the device only gives after a biometric check.
/// </summary>
/// <param name="CredentialId">The identifier of the passkey, in Base64.</param>
/// <param name="SecretSalt">The random value that gives the secret of the passkey, in Base64.</param>
/// <param name="KeySalt">The salt of the key of the vault, in Base64: another one means that the passphrase changed.</param>
/// <param name="Iterations">The number of PBKDF2 iterations of the key of the vault.</param>
/// <param name="Iv">The initialization vector, in Base64.</param>
/// <param name="WrappedKey">The encrypted key, in Base64.</param>
public sealed record BiometricKey(string CredentialId, string SecretSalt, string KeySalt, int Iterations, string Iv, string WrappedKey);

/// <summary>
/// What this device stores to open the vault of a user with biometrics.
/// </summary>
/// <param name="Key">The encrypted key.</param>
/// <param name="PassphraseTypedAt">The last time the passphrase was typed.</param>
public sealed record BiometricRecord(BiometricKey Key, DateTimeOffset PassphraseTypedAt);

/// <summary>
/// Biometric check of the device and encryption of the key of the vault. The keys it opens are kept by <see cref="ICryptoService"/>.
/// </summary>
public interface IBiometricCrypto
{
    /// <summary>
    /// Tell whether this device and this browser can be asked for a biometric check.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when they can.</returns>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Check the passphrase, create a passkey and encrypt the key of the vault with its secret.
    /// </summary>
    /// <param name="encryptedFileJson">The stored vault.</param>
    /// <param name="password">The passphrase of the vault.</param>
    /// <param name="userName">The name shown by the device with the passkey.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted key.</returns>
    /// <exception cref="VaultException">The passphrase is wrong, or the check is cancelled or impossible.</exception>
    Task<BiometricKey> ProtectKeyAsync(string encryptedFileJson, string password, string userName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open the stored vault after a biometric check.
    /// </summary>
    /// <param name="encryptedFileJson">The stored vault.</param>
    /// <param name="key">The encrypted key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries and the handle of the key.</returns>
    /// <exception cref="VaultException">The check is cancelled or impossible, or the key does not open this vault.</exception>
    Task<OpenedVaultFile> OpenAsync(string encryptedFileJson, BiometricKey key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tell whether an encrypted key is still the one of a vault, without any check.
    /// </summary>
    /// <param name="encryptedFileJson">The stored vault.</param>
    /// <param name="key">The encrypted key.</param>
    /// <returns><c>false</c> when the passphrase of the vault changed.</returns>
    bool IsKeyOf(string encryptedFileJson, BiometricKey key);

    /// <summary>
    /// Tell the device that a passkey is no longer used. Some browsers then hide or delete it; the others do nothing.
    /// </summary>
    /// <param name="key">The encrypted key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task ReleaseAsync(BiometricKey key, CancellationToken cancellationToken = default);
}

/// <summary>
/// Storage, on this device only, of what opens the vaults with biometrics.
/// </summary>
public interface IBiometricStorage
{
    /// <summary>
    /// Read the record of a user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The record; <c>null</c> when biometrics are not enabled.</returns>
    Task<BiometricRecord?> LoadBiometricsAsync(VaultUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store the record of a user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="record">The record; <c>null</c> to delete it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task SaveBiometricsAsync(VaultUser user, BiometricRecord? record, CancellationToken cancellationToken = default);
}

/// <summary>
/// Opening of the vaults with the biometrics of the device, instead of the passphrase.
/// </summary>
/// <param name="vault">The vault.</param>
/// <param name="vaultStorage">The storage of the encrypted vaults.</param>
/// <param name="storage">The storage of the encrypted keys.</param>
/// <param name="crypto">The biometric check.</param>
/// <param name="options">The settings.</param>
/// <param name="timeProvider">The clock.</param>
public sealed class VaultBiometrics(
    VaultService vault,
    IVaultStorage vaultStorage,
    IBiometricStorage storage,
    IBiometricCrypto crypto,
    VaultBiometricsOptions options,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Tell whether this device and this browser are compatible.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when biometrics can be enabled.</returns>
    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        return crypto.IsAvailableAsync(cancellationToken);
    }

    /// <summary>
    /// Get what biometrics can do for a user. A key made useless by a new passphrase is deleted.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state.</returns>
    public async Task<VaultBiometricsState> GetStateAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!await crypto.IsAvailableAsync(cancellationToken))
        {
            return VaultBiometricsState.Unavailable;
        }

        return await LoadAsync(user, cancellationToken) switch
        {
            null => VaultBiometricsState.Disabled,
            { } record when IsPassphraseRequired(record) => VaultBiometricsState.PassphraseRequired,
            _ => VaultBiometricsState.Ready
        };
    }

    /// <summary>
    /// Enable biometrics for the user of the open vault, on this device.
    /// </summary>
    /// <param name="password">The passphrase, checked again: an open vault left unattended must not be enough.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">The vault is locked, the passphrase is wrong, or the check is cancelled or impossible: nothing is enabled.</exception>
    public async Task EnableAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        var user = vault.User ?? throw new VaultException(VaultErrorCode.Locked);
        var key = await crypto.ProtectKeyAsync(vault.GetStoredFile(user), password, user.Name, cancellationToken);
        await storage.SaveBiometricsAsync(user, new BiometricRecord(key, timeProvider.GetUtcNow()), cancellationToken);
    }

    /// <summary>
    /// Disable biometrics for a user on this device; nothing happens when they are not enabled.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task DisableAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await storage.LoadBiometricsAsync(user, cancellationToken) is { } record)
        {
            await storage.SaveBiometricsAsync(user, null, cancellationToken);
            await crypto.ReleaseAsync(record.Key, cancellationToken);
        }
    }

    /// <summary>
    /// Unlock the stored vault of a user after a biometric check.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="VaultException">Biometrics are not enabled, the passphrase is required, or the check is cancelled or impossible.</exception>
    public async Task UnlockAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var record = await LoadAsync(user, cancellationToken);
        if (record is null || IsPassphraseRequired(record))
        {
            throw new VaultException(VaultErrorCode.BiometricsUnavailable);
        }

        await vault.UnlockAsync(user, file => crypto.OpenAsync(file, record.Key, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// The user has just opened the vault with the passphrase: it is not asked again before the end of the delay.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task ConfirmPassphraseAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await LoadAsync(user, cancellationToken) is { } record)
        {
            await storage.SaveBiometricsAsync(user, record with { PassphraseTypedAt = timeProvider.GetUtcNow() }, cancellationToken);
        }
    }

    private async Task<BiometricRecord?> LoadAsync(VaultUser user, CancellationToken cancellationToken)
    {
        if (await storage.LoadBiometricsAsync(user, cancellationToken) is not { } record)
        {
            return null;
        }

        if (await vaultStorage.LoadAsync(user, cancellationToken) is { } file && crypto.IsKeyOf(file, record.Key))
        {
            return record;
        }

        await DisableAsync(user, cancellationToken);
        return null;
    }

    private bool IsPassphraseRequired(BiometricRecord record)
    {
        // A date in the future comes from a clock that was wrong: it must not postpone the question
        var elapsed = timeProvider.GetUtcNow() - record.PassphraseTypedAt;
        return options.PassphraseInterval > TimeSpan.Zero && (elapsed >= options.PassphraseInterval || elapsed < TimeSpan.Zero);
    }
}

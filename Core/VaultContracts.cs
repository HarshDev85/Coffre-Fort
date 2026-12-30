namespace Vault.Core;

/// <summary>
/// Bounds and default value of the key derivation cost (the same bounds are checked by <c>vaultCrypto.js</c>).
/// </summary>
public static class VaultEncryptionDefaults
{
    /// <summary>The lowest number of PBKDF2 iterations accepted, in a file or in the settings.</summary>
    public const int MinimumIterations = 600_000;

    /// <summary>The number of PBKDF2 iterations used when the settings give none.</summary>
    public const int DefaultIterations = 600_000;

    /// <summary>The highest number of PBKDF2 iterations accepted: a forged file must not freeze the browser.</summary>
    public const int MaximumIterations = 5_000_000;
}

/// <summary>
/// Encryption settings of the vault.
/// </summary>
public sealed class VaultEncryptionOptions
{
    /// <summary>Gets or sets the number of PBKDF2 iterations used by the next encryptions.</summary>
    public int Iterations { get; set; } = VaultEncryptionDefaults.DefaultIterations;
}

/// <summary>
/// A file opened with its passphrase.
/// </summary>
/// <param name="KeyHandle">The handle of the key of the file, to release with <see cref="ICryptoService.ForgetKey"/>.</param>
/// <param name="PlaintextJson">The entries, as JSON.</param>
public sealed record OpenedVaultFile(string KeyHandle, string PlaintextJson);

/// <summary>
/// Encryption of the vault with a key derived from the passphrase.
/// </summary>
/// <remarks>
/// The passphrase is only needed to get a key. The key stays inside the encryption service, which gives a handle to use it:
/// neither the passphrase nor the key has to be kept by the caller.
/// </remarks>
public interface ICryptoService
{
    /// <summary>
    /// Create the key of a new vault, with a new salt.
    /// </summary>
    /// <param name="password">The master passphrase.</param>
    /// <param name="iterations">The number of PBKDF2 iterations.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The handle of the key, to release with <see cref="ForgetKey"/>.</returns>
    Task<string> CreateKeyAsync(string password, int iterations, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open an encrypted file with its passphrase and keep its key.
    /// </summary>
    /// <param name="encryptedFileJson">The encrypted file, as JSON (see <see cref="VaultFileEnvelope"/>).</param>
    /// <param name="password">The passphrase of the file.</param>
    /// <param name="iterations">The number of PBKDF2 iterations wanted for the next encryptions; a file already using more keeps its own number.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries and the handle of the key.</returns>
    /// <exception cref="VaultException">The file is invalid or altered, or the passphrase is wrong: no key is kept.</exception>
    Task<OpenedVaultFile> OpenAsync(string encryptedFileJson, string password, int iterations, CancellationToken cancellationToken = default);

    /// <summary>
    /// Encrypt the entries with a kept key, with a new initialization vector.
    /// </summary>
    /// <param name="keyHandle">The handle of the key.</param>
    /// <param name="plaintextJson">The entries, as JSON.</param>
    /// <param name="updatedAt">The date written in the file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted file, as JSON (see <see cref="VaultFileEnvelope"/>).</returns>
    Task<string> EncryptAsync(string keyHandle, string plaintextJson, DateTimeOffset updatedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decrypt an encrypted file with a kept key.
    /// </summary>
    /// <param name="keyHandle">The handle of the key.</param>
    /// <param name="encryptedFileJson">The encrypted file, as JSON.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries, as JSON.</returns>
    /// <exception cref="VaultException">The file is invalid or altered, or was encrypted with another key.</exception>
    Task<string> DecryptAsync(string keyHandle, string encryptedFileJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Release a key: it can no longer be used. Nothing happens when it is already released.
    /// </summary>
    /// <param name="keyHandle">The handle of the key.</param>
    void ForgetKey(string keyHandle);
}

/// <summary>
/// Local storage of the encrypted vaults, one per user: it never receives decrypted data.
/// </summary>
public interface IVaultStorage
{
    /// <summary>
    /// Read the stored vault of a user.
    /// </summary>
    /// <param name="user">The user of the vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted vault; <c>null</c> when none is stored.</returns>
    Task<string?> LoadAsync(VaultUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store a vault, whatever is already stored (see <see cref="ReplaceAsync"/> to detect a concurrent change).
    /// </summary>
    /// <param name="user">The user of the vault.</param>
    /// <param name="encryptedFileJson">The encrypted vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task SaveAsync(VaultUser user, string encryptedFileJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store a vault only if the stored vault is still the expected one, checked and written atomically
    /// (another tab of the same browser may have changed it).
    /// </summary>
    /// <param name="user">The user of the vault.</param>
    /// <param name="expectedFileJson">The stored vault this instance last read or wrote; <c>null</c> when none is stored.</param>
    /// <param name="encryptedFileJson">The new encrypted vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, and nothing written, when the stored vault is not the expected one.</returns>
    Task<bool> ReplaceAsync(VaultUser user, string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read the vault stored by a version of the application that had a single vault, without user.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted vault; <c>null</c> when there is none, or when it already has a user.</returns>
    Task<string?> LoadUnnamedAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Give the vault without user, and its synchronisation settings, to a user who has none. Everything is done, or nothing.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="expectedFileJson">The vault without user, as last read.</param>
    /// <param name="encryptedFileJson">The vault to store for the user: the same one, or a backup that replaces it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, and nothing written, when the vault without user is not the expected one or the user already has a vault.</returns>
    Task<bool> AssignUnnamedAsync(VaultUser user, string expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store a vault under the new name of its user, with its synchronisation settings, and keep this name as the last one typed.
    /// Everything is done, or nothing.
    /// </summary>
    /// <remarks>
    /// The former folder is added to <see cref="VaultSyncSettings.FormerFolders"/>. When only the way to write the name
    /// changes (same <see cref="VaultUser.Id"/>), the vault and the settings stay where they are.
    /// </remarks>
    /// <param name="user">The user of the vault.</param>
    /// <param name="newUser">The user with the new name.</param>
    /// <param name="expectedFileJson">The stored vault this instance last read or wrote.</param>
    /// <param name="encryptedFileJson">The vault to store.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, and nothing written, when the stored vault is not the expected one or the new name already has a vault.</returns>
    Task<bool> RenameAsync(VaultUser user, VaultUser newUser, string expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default);
}

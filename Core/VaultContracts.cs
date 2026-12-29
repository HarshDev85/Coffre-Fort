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
/// Encryption of the vault with a key derived from the passphrase.
/// </summary>
public interface ICryptoService
{
    /// <summary>
    /// Encrypt the entries, with a new salt and a new initialization vector.
    /// </summary>
    /// <param name="plaintextJson">The entries, as JSON.</param>
    /// <param name="password">The master passphrase.</param>
    /// <param name="updatedAt">The date written in the file.</param>
    /// <param name="iterations">The number of PBKDF2 iterations.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted file, as JSON (see <see cref="VaultFileEnvelope"/>).</returns>
    Task<string> EncryptAsync(
        string plaintextJson,
        string password,
        DateTimeOffset updatedAt,
        int iterations = VaultEncryptionDefaults.DefaultIterations,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Decrypt an encrypted file.
    /// </summary>
    /// <param name="encryptedFileJson">The encrypted file, as JSON.</param>
    /// <param name="password">The passphrase of the file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries, as JSON.</returns>
    /// <exception cref="VaultException">The file is invalid or altered, or the passphrase is wrong.</exception>
    Task<string> DecryptAsync(
        string encryptedFileJson,
        string password,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Local storage of the encrypted vault: it never receives decrypted data.
/// </summary>
public interface IVaultStorage
{
    /// <summary>
    /// Read the stored vault.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The encrypted vault; <c>null</c> when none is stored.</returns>
    Task<string?> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Store a vault, whatever is already stored (see <see cref="ReplaceAsync"/> to detect a concurrent change).
    /// </summary>
    /// <param name="encryptedFileJson">The encrypted vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task SaveAsync(string encryptedFileJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Store a vault only if the stored vault is still the expected one, checked and written atomically
    /// (another tab of the same browser may have changed it).
    /// </summary>
    /// <param name="expectedFileJson">The stored vault this instance last read or wrote; <c>null</c> when none is stored.</param>
    /// <param name="encryptedFileJson">The new encrypted vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, and nothing written, when the stored vault is not the expected one.</returns>
    Task<bool> ReplaceAsync(string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete the stored vault.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task ClearAsync(CancellationToken cancellationToken = default);
}

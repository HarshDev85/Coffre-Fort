namespace Vault.Core;

/// <summary>
/// Stable identifiers of the vault errors that can be shown to the user.
/// </summary>
/// <remarks>
/// The UI layer maps each value to a translated message; the values never carry sensitive data.
/// </remarks>
public enum VaultErrorCode
{
    /// <summary>The operation requires an unlocked vault.</summary>
    Locked,

    /// <summary>The master passphrase of a new vault is shorter than <see cref="VaultPassphrasePolicy.MinimumLength"/>.</summary>
    PassphraseTooShort,

    /// <summary>The user has no vault on this device.</summary>
    VaultNotFound,

    /// <summary>The new name of a user already has a vault on this device, or files in the remote folder.</summary>
    UserNameTaken,

    /// <summary>The file is not a valid encrypted vault file.</summary>
    InvalidFile,

    /// <summary>The file uses a schema version, KDF or cipher that is not supported.</summary>
    UnsupportedFormat,

    /// <summary>Decryption failed: wrong passphrase or altered file.</summary>
    DecryptionFailed,

    /// <summary>The decrypted content is not a valid list of entries.</summary>
    InvalidContent,

    /// <summary>The decrypted content was written by a newer version of the application.</summary>
    NewerContent,

    /// <summary>An entry is invalid (missing label or password, invalid metadata).</summary>
    InvalidEntry,

    /// <summary>An entry with the same identifier already exists.</summary>
    DuplicateEntry,

    /// <summary>The entry to update does not exist.</summary>
    EntryNotFound,

    /// <summary>The entry is too long to be sent to another user.</summary>
    ShareTooLarge,

    /// <summary>The biometric check was refused, cancelled or too long.</summary>
    BiometricsCancelled,

    /// <summary>The device or the browser cannot open the vault with biometrics, or no longer can.</summary>
    BiometricsUnavailable,

    /// <summary>The browser cryptography API is unavailable (non-secure context).</summary>
    CryptoUnavailable,

    /// <summary>
    /// The stored vault was changed elsewhere (another tab) since it was read: nothing was written, and the vault
    /// was reloaded (or locked when it can no longer be opened with the same passphrase).
    /// </summary>
    ModifiedElsewhere,

    /// <summary>The local storage is unavailable.</summary>
    StorageUnavailable,

    /// <summary>Reading or writing the local storage failed.</summary>
    StorageFailed,

    /// <summary>The remote folder does not answer: away from home, no network, or the router is off.</summary>
    RemoteUnreachable,

    /// <summary>The remote folder refuses the account.</summary>
    RemoteUnauthorized,

    /// <summary>The remote folder gave an unexpected answer.</summary>
    RemoteFailed
}

/// <summary>
/// An expected vault error, identified by a <see cref="VaultErrorCode"/>.
/// </summary>
public sealed class VaultException : Exception
{

    /// <summary>
    /// Initializes a new instance of the <see cref="VaultException"/> class.
    /// </summary>
    /// <param name="code">The error code.</param>
    /// <param name="innerException">The exception that caused this error, if any.</param>
    public VaultException(VaultErrorCode code, Exception? innerException = null)
        : base($"Vault error: {code}.", innerException)
    {
        Code = code;
    }

    /// <summary>
    /// Gets the error code.
    /// </summary>
    public VaultErrorCode Code { get; }

}

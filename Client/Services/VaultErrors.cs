using Microsoft.JSInterop;

namespace Vault.Client.Services;

/// <summary>
/// Converts the vault errors into translated user messages and the JavaScript error codes into <see cref="VaultException"/>.
/// </summary>
public static class VaultErrors
{

    /// <summary>
    /// JavaScript error codes (see <c>vaultCrypto.js</c>, <c>vaultBiometrics.js</c>, <c>vaultSharing.js</c>, <c>vaultStorage.js</c> and <c>vaultRemote.js</c> in <c>wwwroot/js</c>) and their .NET equivalent.
    /// </summary>
    private static readonly (string JsCode, VaultErrorCode Code)[] _jsCodes =
    [
        ("VAULT_INVALID_FILE", VaultErrorCode.InvalidFile),
        ("VAULT_UNSUPPORTED_FORMAT", VaultErrorCode.UnsupportedFormat),
        ("VAULT_DECRYPTION_FAILED", VaultErrorCode.DecryptionFailed),
        ("VAULT_LOCKED", VaultErrorCode.Locked),
        ("VAULT_CRYPTO_UNAVAILABLE", VaultErrorCode.CryptoUnavailable),
        ("VAULT_BIOMETRICS_CANCELLED", VaultErrorCode.BiometricsCancelled),
        ("VAULT_BIOMETRICS_UNAVAILABLE", VaultErrorCode.BiometricsUnavailable),
        ("VAULT_STORAGE_UNAVAILABLE", VaultErrorCode.StorageUnavailable),
        ("VAULT_STORAGE_FAILED", VaultErrorCode.StorageFailed),
        ("VAULT_REMOTE_UNREACHABLE", VaultErrorCode.RemoteUnreachable),
        ("VAULT_REMOTE_UNAUTHORIZED", VaultErrorCode.RemoteUnauthorized),
        ("VAULT_REMOTE_FAILED", VaultErrorCode.RemoteFailed)
    ];

    /// <summary>
    /// Converts an error raised by a vault JavaScript module into a <see cref="VaultException"/>.
    /// </summary>
    /// <param name="exception">The JavaScript exception.</param>
    /// <param name="fallback">The code used when the JavaScript error has no known code.</param>
    /// <returns>The vault exception to throw.</returns>
    public static VaultException FromJs(JSException exception, VaultErrorCode fallback)
    {
        foreach (var (jsCode, code) in _jsCodes)
        {
            if (exception.Message.StartsWith(jsCode, StringComparison.Ordinal))
            {
                return new VaultException(code, exception);
            }
        }

        return new VaultException(fallback, exception);
    }

    /// <summary>
    /// Gets the translated message to show for an exception, with its parameters (e.g. the minimum passphrase length).
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>A translated message that never contains sensitive data.</returns>
    public static string GetMessage(Exception exception)
    {
        var key = GetMessageKey(exception)[1..];
        return exception is VaultException { Code: VaultErrorCode.PassphraseTooShort }
            ? key.Translate(VaultPassphrasePolicy.MinimumLength)
            : key.Translate();
    }

    /// <summary>
    /// Gets the dictionary key (with its "#" prefix) of the message to show for an exception.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The dictionary key of a message that never contains sensitive data.</returns>
    public static string GetMessageKey(Exception exception)
    {
        return exception switch
        {
            VaultException vaultException => vaultException.Code switch
            {
                VaultErrorCode.Locked => "#vaultErrorLocked",
                VaultErrorCode.PassphraseTooShort => "#vaultErrorPassphraseTooShort",
                VaultErrorCode.VaultNotFound => "#vaultErrorVaultNotFound",
                VaultErrorCode.UserNameTaken => "#vaultErrorUserNameTaken",
                VaultErrorCode.InvalidFile => "#vaultErrorInvalidFile",
                VaultErrorCode.UnsupportedFormat => "#vaultErrorUnsupportedFormat",
                VaultErrorCode.DecryptionFailed => "#vaultErrorDecryptionFailed",
                VaultErrorCode.InvalidContent => "#vaultErrorInvalidContent",
                VaultErrorCode.NewerContent => "#vaultErrorNewerContent",
                VaultErrorCode.InvalidEntry => "#vaultErrorInvalidEntry",
                VaultErrorCode.DuplicateEntry => "#vaultErrorDuplicateEntry",
                VaultErrorCode.EntryNotFound => "#vaultErrorEntryNotFound",
                VaultErrorCode.ShareTooLarge => "#vaultErrorShareTooLarge",
                VaultErrorCode.BiometricsCancelled => "#vaultErrorBiometricsCancelled",
                VaultErrorCode.BiometricsUnavailable => "#vaultErrorBiometricsUnavailable",
                VaultErrorCode.CryptoUnavailable => "#vaultErrorCryptoUnavailable",
                VaultErrorCode.ModifiedElsewhere => "#vaultErrorModifiedElsewhere",
                VaultErrorCode.StorageUnavailable => "#vaultErrorStorageUnavailable",
                VaultErrorCode.StorageFailed => "#vaultErrorStorageFailed",
                VaultErrorCode.RemoteUnreachable => "#vaultErrorRemoteUnreachable",
                VaultErrorCode.RemoteUnauthorized => "#vaultErrorRemoteUnauthorized",
                VaultErrorCode.RemoteFailed => "#vaultErrorRemoteFailed",
                _ => "#vaultErrorUnexpected"
            },
            _ => "#vaultErrorUnexpected"
        };
    }

}

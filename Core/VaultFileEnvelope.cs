namespace Vault.Core;

/// <summary>
/// The encrypted file (<c>.enc</c>), as stored in the browser and exported: only the encryption metadata is readable.
/// </summary>
public sealed record VaultFileEnvelope
{
    /// <summary>Gets the version of the file format.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Gets the function deriving the key from the passphrase.</summary>
    public string Kdf { get; init; } = "PBKDF2-SHA256";

    /// <summary>Gets the number of iterations of the key derivation.</summary>
    public int Iterations { get; init; }

    /// <summary>Gets the salt of the key derivation (Base64, 16 bytes).</summary>
    public required string Salt { get; init; }

    /// <summary>Gets the authenticated encryption algorithm.</summary>
    public string Cipher { get; init; } = "AES-256-GCM";

    /// <summary>Gets the initialization vector (Base64, 12 bytes), new for each encryption.</summary>
    public required string Iv { get; init; }

    /// <summary>Gets the encrypted entries followed by the authentication tag (Base64).</summary>
    public required string Ciphertext { get; init; }

    /// <summary>Gets the date of the encryption (UTC), authenticated with the other metadata.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}

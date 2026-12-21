namespace Vault.Core;

public sealed record VaultFileEnvelope
{
    public int SchemaVersion { get; init; } = 1;
    public string Kdf { get; init; } = "PBKDF2-SHA256";
    public int Iterations { get; init; }
    public required string Salt { get; init; }
    public string Cipher { get; init; } = "AES-256-GCM";
    public required string Iv { get; init; }
    public required string Ciphertext { get; init; }
    public required DateTimeOffset UpdatedAt { get; init; }
}
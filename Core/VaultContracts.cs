namespace Vault.Core;

public static class VaultEncryptionDefaults
{
    public const int MinimumIterations = 600_000;
    public const int DefaultIterations = 600_000;
    public const int MaximumIterations = 5_000_000;
}

public sealed class VaultEncryptionOptions
{
    public int Iterations { get; set; } = VaultEncryptionDefaults.DefaultIterations;
}

public interface ICryptoService
{
    Task<string> EncryptAsync(
        string plaintextJson,
        string password,
        DateTimeOffset updatedAt,
        int iterations = VaultEncryptionDefaults.DefaultIterations,
        CancellationToken cancellationToken = default);

    Task<string> DecryptAsync(
        string encryptedFileJson,
        string password,
        CancellationToken cancellationToken = default);
}

public interface IVaultStorage
{
    Task<string?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(string encryptedFileJson, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}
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

    /// <summary>
    /// Store a vault only if the stored vault is still the expected one, checked and written atomically
    /// (another tab of the same browser may have changed it).
    /// </summary>
    /// <param name="expectedFileJson">The stored vault this instance last read or wrote; <c>null</c> when none is stored.</param>
    /// <param name="encryptedFileJson">The new encrypted vault.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, and nothing written, when the stored vault is not the expected one.</returns>
    Task<bool> ReplaceAsync(string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}
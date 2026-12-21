using System.Globalization;
using System.Text.Json;
using Microsoft.JSInterop;
using Vault.Core;

namespace Vault.Web;

public sealed class WebCryptoService(IJSRuntime jsRuntime) : ICryptoService, IAsyncDisposable
{
    private const int MaximumIterations = 5_000_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private IJSObjectReference? _module;

    public async Task<string> EncryptAsync(
        string plaintextJson,
        string password,
        DateTimeOffset updatedAt,
        int iterations = VaultEncryptionDefaults.DefaultIterations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintextJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ValidateIterations(iterations);

        var module = await GetModuleAsync();
        return await module.InvokeAsync<string>(
            "encrypt",
            cancellationToken,
            plaintextJson,
            password,
            updatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            iterations);
    }

    public async Task<string> DecryptAsync(
        string encryptedFileJson,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var envelope = JsonSerializer.Deserialize<VaultFileEnvelope>(encryptedFileJson, JsonOptions)
            ?? throw new InvalidDataException("Le fichier du coffre est invalide.");
        if (envelope.SchemaVersion != 1 ||
            envelope.Kdf != "PBKDF2-SHA256" ||
            envelope.Cipher != "AES-256-GCM" ||
            envelope.Iterations < VaultEncryptionDefaults.MinimumIterations ||
            envelope.Iterations > MaximumIterations ||
            envelope.UpdatedAt.Offset != TimeSpan.Zero)
        {
            throw new InvalidDataException("Le format du fichier du coffre n’est pas pris en charge.");
        }

        var module = await GetModuleAsync();
        return await module.InvokeAsync<string>("decrypt", cancellationToken, encryptedFileJson, password);
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.DisposeAsync();
        }
    }

    private async ValueTask<IJSObjectReference> GetModuleAsync()
    {
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultCrypto.js");
        return _module;
    }

    private static void ValidateIterations(int iterations)
    {
        if (iterations < VaultEncryptionDefaults.MinimumIterations || iterations > MaximumIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations));
        }
    }
}
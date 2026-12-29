using Microsoft.JSInterop;
using System.Globalization;
using System.Text.Json;
using Vault.Client.Services;

namespace Vault.Client;

/// <summary>
/// Encrypts the vault with the Web Crypto API of the browser (<c>wwwroot/js/vaultCrypto.js</c>): PBKDF2-SHA-256 and AES-256-GCM.
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
public sealed class WebCryptoService(IJSRuntime jsRuntime) : ICryptoService, IAsyncDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private IJSObjectReference? _module;

    /// <inheritdoc/>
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

        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<string>(
                "encrypt",
                cancellationToken,
                plaintextJson,
                password,
                updatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                iterations);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.CryptoUnavailable);
        }
    }

    /// <inheritdoc/>
    public async Task<string> DecryptAsync(
        string encryptedFileJson,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        VaultFileEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<VaultFileEnvelope>(encryptedFileJson, _jsonOptions);
        }
        catch (JsonException ex)
        {
            throw new VaultException(VaultErrorCode.InvalidFile, ex);
        }

        if (envelope is null)
        {
            throw new VaultException(VaultErrorCode.InvalidFile);
        }

        if (envelope.SchemaVersion != 1 ||
            envelope.Kdf != "PBKDF2-SHA256" ||
            envelope.Cipher != "AES-256-GCM" ||
            envelope.Iterations < VaultEncryptionDefaults.MinimumIterations ||
            envelope.Iterations > VaultEncryptionDefaults.MaximumIterations ||
            envelope.UpdatedAt.Offset != TimeSpan.Zero)
        {
            throw new VaultException(VaultErrorCode.UnsupportedFormat);
        }

        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<string>("decrypt", cancellationToken, encryptedFileJson, password);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.DecryptionFailed);
        }
    }

    /// <summary>
    /// Release the JavaScript module.
    /// </summary>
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
        if (iterations < VaultEncryptionDefaults.MinimumIterations ||
            iterations > VaultEncryptionDefaults.MaximumIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations));
        }
    }
}

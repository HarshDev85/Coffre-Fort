using Microsoft.JSInterop;
using System.Globalization;
using System.Text.Json;
using Vault.Client.Services;

namespace Vault.Client;

/// <summary>
/// Encrypts the vault with the Web Crypto API of the browser (<c>wwwroot/js/vaultCrypto.js</c>): PBKDF2-SHA-256 and AES-256-GCM.
/// </summary>
/// <remarks>
/// The keys are not extractable and stay in the JavaScript module.
/// </remarks>
/// <param name="jsRuntime">The JavaScript runtime.</param>
public sealed class WebCryptoService(IJSRuntime jsRuntime) : ICryptoService, IAsyncDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private IJSInProcessObjectReference? _module;

    /// <inheritdoc/>
    public async Task<string> CreateKeyAsync(string password, int iterations, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ValidateIterations(iterations);

        try
        {
            var module = await GetModuleAsync();
            // Not cancelled during the call: the key would be kept without anyone knowing its handle
            var keyHandle = await module.InvokeAsync<string>("createKey", CancellationToken.None, password, iterations);
            ThrowIfCancelled(keyHandle, cancellationToken);
            return keyHandle;
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.CryptoUnavailable);
        }
    }

    /// <inheritdoc/>
    public async Task<OpenedVaultFile> OpenAsync(string encryptedFileJson, string password, int iterations, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ValidateIterations(iterations);
        ValidateEnvelope(encryptedFileJson);

        try
        {
            var module = await GetModuleAsync();
            // Not cancelled during the call: the key would be kept without anyone knowing its handle
            var opened = await module.InvokeAsync<OpenedVaultFile>("open", CancellationToken.None, encryptedFileJson, password, iterations);
            ThrowIfCancelled(opened.KeyHandle, cancellationToken);
            return opened;
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.DecryptionFailed);
        }
    }

    /// <inheritdoc/>
    public async Task<string> EncryptAsync(string keyHandle, string plaintextJson, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyHandle);
        ArgumentNullException.ThrowIfNull(plaintextJson);

        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<string>(
                "encrypt",
                cancellationToken,
                keyHandle,
                plaintextJson,
                updatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.CryptoUnavailable);
        }
    }

    /// <inheritdoc/>
    public async Task<string> DecryptAsync(string keyHandle, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyHandle);
        ValidateEnvelope(encryptedFileJson);

        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<string>("decrypt", cancellationToken, keyHandle, encryptedFileJson);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.DecryptionFailed);
        }
    }

    /// <inheritdoc/>
    public void ForgetKey(string keyHandle)
    {
        // Synchronous, so that the key is already gone when the vault is shown as locked
        _module?.InvokeVoid("forget", keyHandle);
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

    private async ValueTask<IJSInProcessObjectReference> GetModuleAsync()
    {
        _module ??= await jsRuntime.InvokeAsync<IJSInProcessObjectReference>("import", "./js/vaultCrypto.js");
        return _module;
    }

    private void ThrowIfCancelled(string keyHandle, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            ForgetKey(keyHandle);
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static void ValidateEnvelope(string encryptedFileJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);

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

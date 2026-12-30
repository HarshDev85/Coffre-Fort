using Microsoft.JSInterop;
using System.Text.Json;

namespace Vault.Client.Services;

/// <summary>
/// Asks the device for a biometric check with the Web Authentication API of the browser (<c>wwwroot/js/vaultBiometrics.js</c>).
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
/// <param name="crypto">The encryption service, which keeps the keys of the open vaults.</param>
/// <param name="configuration">The application settings, for the name shown by the device.</param>
public sealed class WebBiometricCrypto(IJSRuntime jsRuntime, ICryptoService crypto, IConfiguration configuration) : IBiometricCrypto, IAsyncDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private IJSObjectReference? _module;

    /// <inheritdoc/>
    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        return InvokeAsync<bool>("isAvailable", cancellationToken);
    }

    /// <inheritdoc/>
    public Task<BiometricKey> ProtectKeyAsync(string encryptedFileJson, string password, string userName, CancellationToken cancellationToken = default)
    {
        // Not cancelled during the call: the passkey would be created without anyone knowing it
        return InvokeAsync<BiometricKey>("protectKey", CancellationToken.None, encryptedFileJson, password, configuration["App:Name"] ?? "Vault", userName);
    }

    /// <inheritdoc/>
    public async Task<OpenedVaultFile> OpenAsync(string encryptedFileJson, BiometricKey key, CancellationToken cancellationToken = default)
    {
        // Not cancelled during the call: the key would be kept without anyone knowing its handle
        var opened = await InvokeAsync<OpenedVaultFile>("open", CancellationToken.None, encryptedFileJson, key);
        if (cancellationToken.IsCancellationRequested)
        {
            crypto.ForgetKey(opened.KeyHandle);
            throw new OperationCanceledException(cancellationToken);
        }

        return opened;
    }

    /// <inheritdoc/>
    public bool IsKeyOf(string encryptedFileJson, BiometricKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        try
        {
            return JsonSerializer.Deserialize<VaultFileEnvelope>(encryptedFileJson, _jsonOptions) is { } envelope &&
                envelope.Salt == key.KeySalt &&
                envelope.Iterations == key.Iterations;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public Task ReleaseAsync(BiometricKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        return InvokeAsync<object?>("release", cancellationToken, key.CredentialId);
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

    private async Task<T> InvokeAsync<T>(string function, CancellationToken cancellationToken, params object[] arguments)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", cancellationToken, "./js/vaultBiometrics.js");
            return await _module.InvokeAsync<T>(function, cancellationToken, arguments);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.BiometricsUnavailable);
        }
    }
}

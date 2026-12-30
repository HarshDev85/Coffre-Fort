using Microsoft.JSInterop;

namespace Vault.Client.Services;

/// <summary>
/// Encrypts the copies sent to another user with the Web Crypto API of the browser (<c>wwwroot/js/vaultSharing.js</c>).
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
public sealed class WebShareCrypto(IJSRuntime jsRuntime) : IShareCrypto, IAsyncDisposable
{
    private IJSObjectReference? _module;

    /// <inheritdoc/>
    public async Task<ShareKeys> CreateKeysAsync(CancellationToken cancellationToken = default)
    {
        return await InvokeAsync<ShareKeys>("createKeys", VaultErrorCode.CryptoUnavailable, cancellationToken) with { CreatedAt = DateTimeOffset.UtcNow };
    }

    /// <inheritdoc/>
    public Task<string> SealAsync(string content, ShareKeys sender, string recipientKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        return InvokeAsync<string>("seal", VaultErrorCode.CryptoUnavailable, cancellationToken, content, sender.SigningPrivateKey, recipientKey);
    }

    /// <inheritdoc/>
    public Task<string> OpenAsync(string file, ShareKeys recipient, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        return InvokeAsync<string>("open", VaultErrorCode.DecryptionFailed, cancellationToken, file, recipient.EncryptionPrivateKey, recipient.EncryptionKey);
    }

    /// <inheritdoc/>
    public Task<string> GetCodeAsync(ShareIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return InvokeAsync<string>("getCode", VaultErrorCode.CryptoUnavailable, cancellationToken, identity.EncryptionKey, identity.SigningKey);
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

    private async Task<T> InvokeAsync<T>(string function, VaultErrorCode fallback, CancellationToken cancellationToken, params object[] arguments)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", cancellationToken, "./js/vaultSharing.js");
            return await _module.InvokeAsync<T>(function, cancellationToken, arguments);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, fallback);
        }
    }
}

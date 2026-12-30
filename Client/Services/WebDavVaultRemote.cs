using Microsoft.JSInterop;
using Vault.Client.Services;

namespace Vault.Client;

/// <summary>
/// Reads and writes the encrypted files of the devices on the home router (<c>wwwroot/js/vaultRemote.js</c>).
/// </summary>
/// <remarks>
/// The folder is always under the address of the application: its security policy forbids any other one.
/// </remarks>
/// <param name="jsRuntime">The JavaScript runtime.</param>
public sealed class WebDavVaultRemote(IJSRuntime jsRuntime) : IVaultRemote, IAsyncDisposable
{
    private IJSObjectReference? _module;

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> ListAsync(string folder, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        return InvokeAsync<IReadOnlyList<string>>("list", cancellationToken, folder, credentials.User, credentials.Password);
    }

    /// <inheritdoc/>
    public Task<string?> ReadAsync(string folder, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(credentials);
        return InvokeAsync<string?>("read", cancellationToken, folder, fileName, credentials.User, credentials.Password);
    }

    /// <inheritdoc/>
    public async Task WriteAsync(string folder, string fileName, string encryptedFileJson, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        ArgumentNullException.ThrowIfNull(credentials);
        await InvokeAsync<object?>("write", cancellationToken, folder, fileName, encryptedFileJson, credentials.User, credentials.Password);
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(string folder, string fileName, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(credentials);
        await InvokeAsync<object?>("remove", cancellationToken, folder, fileName, credentials.User, credentials.Password);
    }

    /// <inheritdoc/>
    public async Task DeleteEmptyFolderAsync(string folder, VaultRemoteCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(credentials);
        await InvokeAsync<object?>("removeEmptyFolder", cancellationToken, folder, credentials.User, credentials.Password);
    }

    /// <summary>
    /// Suggest a name for this device, e.g. <c>Windows-Edge</c>.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The suggested name.</returns>
    public Task<string> SuggestDeviceNameAsync(CancellationToken cancellationToken = default)
    {
        return InvokeAsync<string>("suggestDeviceName", cancellationToken);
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

    private async Task<T> InvokeAsync<T>(string function, CancellationToken cancellationToken, params object?[] arguments)
    {
        try
        {
            _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultRemote.js");
            return await _module.InvokeAsync<T>(function, cancellationToken, arguments);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.RemoteFailed);
        }
    }
}

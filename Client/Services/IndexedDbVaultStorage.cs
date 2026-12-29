using Microsoft.JSInterop;
using Vault.Client.Services;

namespace Vault.Client;

/// <summary>
/// Stores the encrypted vault and the synchronisation settings in the IndexedDB database of the browser (<c>wwwroot/js/vaultStorage.js</c>).
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
public sealed class IndexedDbVaultStorage(IJSRuntime jsRuntime) : IVaultStorage, IVaultSyncSettingsStorage, IAsyncDisposable
{
    private IJSObjectReference? _module;

    /// <inheritdoc/>
    public async Task<string?> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<string?>("load", cancellationToken);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    /// <inheritdoc/>
    public async Task SaveAsync(string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        try
        {
            var module = await GetModuleAsync();
            await module.InvokeVoidAsync("save", cancellationToken, encryptedFileJson);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    /// <inheritdoc/>
    public async Task<bool> ReplaceAsync(string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<bool>("replace", cancellationToken, expectedFileJson, encryptedFileJson);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    /// <inheritdoc/>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await GetModuleAsync();
            await module.InvokeVoidAsync("clear", cancellationToken);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    /// <inheritdoc/>
    public async Task<VaultSyncSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<VaultSyncSettings?>("loadSyncSettings", cancellationToken);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    /// <inheritdoc/>
    public async Task SaveSettingsAsync(VaultSyncSettings? settings, CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await GetModuleAsync();
            await module.InvokeVoidAsync("saveSyncSettings", cancellationToken, settings);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    /// <summary>
    /// Download an encrypted vault as a file.
    /// </summary>
    /// <param name="encryptedFileJson">The encrypted vault.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task DownloadAsync(string encryptedFileJson, string fileName, CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync();
        await module.InvokeVoidAsync("download", cancellationToken, encryptedFileJson, fileName);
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
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultStorage.js");
        return _module;
    }
}

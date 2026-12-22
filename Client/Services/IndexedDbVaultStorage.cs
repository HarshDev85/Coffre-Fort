using Microsoft.JSInterop;
using Vault.Client.Services;

namespace Vault.Client;

public sealed class IndexedDbVaultStorage(IJSRuntime jsRuntime) : IVaultStorage, IAsyncDisposable
{
    private IJSObjectReference? _module;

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

    public async Task DownloadAsync(string encryptedFileJson, string fileName, CancellationToken cancellationToken = default)
    {
        var module = await GetModuleAsync();
        await module.InvokeVoidAsync("download", cancellationToken, encryptedFileJson, fileName);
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
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultStorage.js");
        return _module;
    }
}
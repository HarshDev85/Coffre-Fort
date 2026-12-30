using Microsoft.JSInterop;
using Vault.Client.Services;

namespace Vault.Client;

/// <summary>
/// Stores the encrypted vaults, the synchronisation settings and the keys for biometrics in the IndexedDB database of the browser (<c>wwwroot/js/vaultStorage.js</c>).
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
public sealed class IndexedDbVaultStorage(IJSRuntime jsRuntime) : IVaultStorage, IVaultSyncSettingsStorage, IBiometricStorage, IAsyncDisposable
{
    private IJSObjectReference? _module;

    /// <summary>
    /// List the users who have a vault on this device.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Their identifiers (see <see cref="VaultUser.Id"/>).</returns>
    public Task<string[]> ListUserIdsAsync(CancellationToken cancellationToken = default)
    {
        return InvokeAsync<string[]>("listUsers", cancellationToken);
    }

    /// <summary>
    /// Read the last name typed to open a vault.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The name, if any.</returns>
    public Task<string?> LoadLastUserNameAsync(CancellationToken cancellationToken = default)
    {
        return InvokeAsync<string?>("loadLastUser", cancellationToken);
    }

    /// <summary>
    /// Keep the last name typed to open a vault, in clear.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public Task SaveLastUserNameAsync(string name, CancellationToken cancellationToken = default)
    {
        return InvokeAsync<object?>("saveLastUser", cancellationToken, name);
    }

    /// <inheritdoc/>
    public Task<string?> LoadAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        return InvokeAsync<string?>("load", cancellationToken, user.Id);
    }

    /// <inheritdoc/>
    public Task SaveAsync(VaultUser user, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        return InvokeAsync<object?>("save", cancellationToken, user.Id, encryptedFileJson);
    }

    /// <inheritdoc/>
    public Task<bool> ReplaceAsync(VaultUser user, string? expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        return InvokeAsync<bool>("replace", cancellationToken, user.Id, expectedFileJson, encryptedFileJson);
    }

    /// <inheritdoc/>
    public Task<string?> LoadUnnamedAsync(CancellationToken cancellationToken = default)
    {
        return InvokeAsync<string?>("loadUnnamed", cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> AssignUnnamedAsync(VaultUser user, string expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        return InvokeAsync<bool>("assignUnnamed", cancellationToken, user.Id, expectedFileJson, encryptedFileJson);
    }

    /// <inheritdoc/>
    public Task<bool> RenameAsync(VaultUser user, VaultUser newUser, string expectedFileJson, string encryptedFileJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);
        return InvokeAsync<bool>("rename", cancellationToken, user.Id, newUser.Id, newUser.Name, expectedFileJson, encryptedFileJson);
    }

    /// <inheritdoc/>
    public Task<VaultSyncSettings?> LoadSettingsAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        return InvokeAsync<VaultSyncSettings?>("loadSyncSettings", cancellationToken, user.Id);
    }

    /// <inheritdoc/>
    public Task SaveSettingsAsync(VaultUser user, VaultSyncSettings? settings, CancellationToken cancellationToken = default)
    {
        return InvokeAsync<object?>("saveSyncSettings", cancellationToken, user.Id, settings);
    }

    /// <inheritdoc/>
    public Task<BiometricRecord?> LoadBiometricsAsync(VaultUser user, CancellationToken cancellationToken = default)
    {
        return InvokeAsync<BiometricRecord?>("loadBiometrics", cancellationToken, user.Id);
    }

    /// <inheritdoc/>
    public Task SaveBiometricsAsync(VaultUser user, BiometricRecord? record, CancellationToken cancellationToken = default)
    {
        return InvokeAsync<object?>("saveBiometrics", cancellationToken, user.Id, record);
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

    /// <summary>
    /// Call a function of the storage module.
    /// </summary>
    private async Task<TResult> InvokeAsync<TResult>(string function, CancellationToken cancellationToken, params object?[] arguments)
    {
        try
        {
            var module = await GetModuleAsync();
            return await module.InvokeAsync<TResult>(function, cancellationToken, arguments);
        }
        catch (JSException ex)
        {
            throw VaultErrors.FromJs(ex, VaultErrorCode.StorageFailed);
        }
    }

    private async ValueTask<IJSObjectReference> GetModuleAsync()
    {
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultStorage.js");
        return _module;
    }
}

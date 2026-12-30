using Microsoft.JSInterop;

namespace Vault.Client.Services;

/// <summary>
/// Settings of the clearing of the clipboard.
/// </summary>
public sealed class VaultClipboardOptions
{
    /// <summary>The number of seconds used when the settings give none.</summary>
    public const int DefaultClearSeconds = 30;

    /// <summary>Gets or sets the time after which a copied password is removed from the clipboard; zero never removes it.</summary>
    public TimeSpan ClearDelay { get; set; } = TimeSpan.FromSeconds(DefaultClearSeconds);
}

/// <summary>
/// Removes a copied password from the clipboard after a delay (<c>wwwroot/js/vaultClipboard.js</c>).
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
/// <param name="options">The settings.</param>
public sealed class VaultClipboard(IJSRuntime jsRuntime, VaultClipboardOptions options) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    /// <summary>
    /// Gets the time after which a copied password is removed; zero when it is never removed.
    /// </summary>
    public TimeSpan ClearDelay => options.ClearDelay;

    /// <summary>
    /// Remove a password from the clipboard after the delay, unless something else was copied in the meantime.
    /// </summary>
    /// <param name="password">The copied password; it is not kept.</param>
    public async Task ScheduleClearAsync(string password)
    {
        if (ClearDelay > TimeSpan.Zero)
        {
            var module = await GetModuleAsync();
            await module.InvokeVoidAsync("scheduleClear", password, ClearDelay.TotalMilliseconds);
        }
    }

    /// <summary>
    /// Give up the removal, because something else is copied.
    /// </summary>
    public async Task CancelClearAsync()
    {
        if (_module is not null)
        {
            await _module.InvokeVoidAsync("cancelClear");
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
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultClipboard.js");
        return _module;
    }
}

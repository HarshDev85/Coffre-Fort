using Microsoft.JSInterop;

namespace Vault.Client.Services;

/// <summary>
/// Follows the activity of the user and the visibility of the page (<c>wwwroot/js/vaultActivity.js</c>) for the automatic lock.
/// </summary>
/// <param name="jsRuntime">The JavaScript runtime.</param>
/// <param name="autoLock">The automatic lock.</param>
public sealed class VaultActivityMonitor(IJSRuntime jsRuntime, VaultAutoLock autoLock) : IAsyncDisposable
{
    private static readonly TimeSpan _checkInterval = TimeSpan.FromSeconds(2);
    private DotNetObjectReference<VaultActivityMonitor>? _reference;
    private IJSObjectReference? _module;
    private Timer? _timer;

    /// <summary>
    /// Start to follow the activity; does nothing when it is already followed or when the automatic lock is disabled.
    /// </summary>
    public async Task StartAsync()
    {
        if (_reference is not null || !autoLock.IsEnabled)
        {
            return;
        }

        _reference = DotNetObjectReference.Create(this);
        _module = await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./js/vaultActivity.js");
        await _module.InvokeVoidAsync("watch", _reference);
        _timer = new Timer(_ => autoLock.Check(), null, _checkInterval, _checkInterval);
    }

    /// <summary>
    /// Called by the JavaScript module when the user is active.
    /// </summary>
    [JSInvokable]
    public void OnActivity()
    {
        autoLock.ReportActivity();
    }

    /// <summary>
    /// Called by the JavaScript module when the page is hidden or visible again.
    /// </summary>
    /// <param name="visible">Indicates whether the page is visible.</param>
    [JSInvokable]
    public void OnVisibilityChanged(bool visible)
    {
        autoLock.ReportVisibility(visible);
    }

    /// <summary>
    /// Stop to follow the activity.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_timer is not null)
        {
            await _timer.DisposeAsync();
        }

        if (_module is not null)
        {
            await _module.InvokeVoidAsync("unwatch");
            await _module.DisposeAsync();
        }

        _reference?.Dispose();
    }
}

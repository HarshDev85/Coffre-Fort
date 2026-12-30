using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Manual backup of the open vault: export to an encrypted file, and import of such a file.
/// </summary>
public partial class VaultBackupPanel : LgComponentBase
{

    private bool _busy;

    /// <summary>
    /// Gets or sets the vault service.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// Gets or sets the browser storage, used to download the encrypted file.
    /// </summary>
    [Inject]
    public IndexedDbVaultStorage Storage { get; set; } = default!;

    /// <summary>
    /// Gets or sets the synchronisation of this device, which brings back the recent changes after an import.
    /// </summary>
    [Inject]
    public VaultSyncManager SyncManager { get; set; } = default!;

    private async Task ExportAsync(ActionEventArgs args)
    {
        _busy = true;
        try
        {
            var userId = VaultService.User?.Id;
            var encryptedFile = await VaultService.ExportAsync(args.CancellationToken);
            await Storage.DownloadAsync(encryptedFile, $"coffre-{userId}-{DateTime.UtcNow:yyyyMMdd}.enc", args.CancellationToken);
            ShowSuccess("#vaultExported");
        }
        catch (OperationCanceledException)
        {
            // Nothing to report
        }
        catch (Exception ex)
        {
            ShowError(VaultErrors.GetMessage(ex));
        }
        finally
        {
            _busy = false;
        }
    }

}

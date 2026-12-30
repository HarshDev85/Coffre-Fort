namespace Vault.Client.Services;

/// <summary>
/// Icon and translated texts for the state of the synchronisation.
/// </summary>
public static class VaultSyncStatus
{

    /// <summary>
    /// Get the icon of the state.
    /// </summary>
    /// <param name="manager">The synchronisation.</param>
    /// <returns>The name of the icon.</returns>
    public static string GetIconName(VaultSyncManager manager)
    {
        return manager.State switch
        {
            VaultSyncState.Disabled => IconNames.All.Cloud,
            VaultSyncState.Running => IconNames.All.CloudArrowUp,
            VaultSyncState.Synchronized when manager.Devices.All(device => device.Problem is null) => IconNames.All.CloudCheckFill,
            VaultSyncState.Failed when IsUnreachable(manager) => IconNames.All.CloudSlash,
            _ => IconNames.All.ExclamationTriangleFill
        };
    }

    /// <summary>
    /// Get the text of the state.
    /// </summary>
    /// <param name="manager">The synchronisation.</param>
    /// <returns>A translated text.</returns>
    public static string GetText(VaultSyncManager manager)
    {
        return manager.State switch
        {
            VaultSyncState.Disabled => "vaultSyncDisabled".Translate(),
            VaultSyncState.Running => "vaultSyncRunning".Translate(),
            VaultSyncState.Synchronized => "vaultSyncDone".Translate(manager.LastSuccess?.ToLocalTime().ToString("HH:mm")),
            VaultSyncState.PasswordRequired => "vaultSyncPasswordRequired".Translate(),
            _ => IsUnreachable(manager) ? "vaultSyncPending".Translate() : VaultErrors.GetMessage(manager.LastError!)
        };
    }

    /// <summary>
    /// Get the reason why the file of a device could not be merged.
    /// </summary>
    /// <param name="problem">The problem.</param>
    /// <returns>A key of the dictionary.</returns>
    public static string GetProblemText(VaultErrorCode problem)
    {
        return problem switch
        {
            VaultErrorCode.DecryptionFailed => "#vaultSyncProblemPassphrase",
            VaultErrorCode.NewerContent => "#vaultSyncProblemNewer",
            _ => "#vaultSyncProblemDamaged"
        };
    }

    private static bool IsUnreachable(VaultSyncManager manager)
    {
        return manager.LastError is VaultException { Code: VaultErrorCode.RemoteUnreachable };
    }

}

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
            VaultSyncState.Running => IconNames.All.ArrowRepeat,
            VaultSyncState.Synchronized when manager.Problems.Count == 0 => IconNames.All.CloudCheckFill,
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
    /// Get the text of a file that could not be merged.
    /// </summary>
    /// <param name="problem">The problem.</param>
    /// <returns>A translated text.</returns>
    public static string GetProblemText(VaultSyncProblem problem)
    {
        var key = problem.Code switch
        {
            VaultErrorCode.DecryptionFailed => "vaultSyncProblemPassphrase",
            VaultErrorCode.NewerContent => "vaultSyncProblemNewer",
            _ => "vaultSyncProblemDamaged"
        };
        return key.Translate(problem.FileName);
    }

    private static bool IsUnreachable(VaultSyncManager manager)
    {
        return manager.LastError is VaultException { Code: VaultErrorCode.RemoteUnreachable };
    }

}

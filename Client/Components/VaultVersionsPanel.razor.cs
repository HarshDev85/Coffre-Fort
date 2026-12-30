namespace Vault.Client.Components;

/// <summary>
/// Comparison of the versions of an entry changed on several devices, to choose the one to keep.
/// </summary>
public partial class VaultVersionsPanel : LgComponentBase
{

    #region fields

    private bool _busy;
    private bool _revealPasswords;
    private List<PasswordEntryVersion> _versions = [];

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the vault service.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// Gets or sets the entry, with its other versions.
    /// </summary>
    [Parameter, EditorRequired]
    public PasswordEntry Entry { get; set; } = default!;

    /// <summary>
    /// Gets or sets the text shown instead of a hidden password.
    /// </summary>
    [Parameter, EditorRequired]
    public string PasswordMask { get; set; } = default!;

    /// <summary>
    /// Gets or sets the callback invoked when a password is copied.
    /// </summary>
    [Parameter]
    public EventCallback<ClipboardTextEventArg> OnPasswordCopy { get; set; }

    /// <summary>
    /// Gets or sets the callback invoked once a version is kept.
    /// </summary>
    [Parameter]
    public EventCallback OnKept { get; set; }

    /// <summary>
    /// Gets or sets the callback invoked when the vault refuses the change.
    /// </summary>
    [Parameter]
    public EventCallback<Exception> OnError { get; set; }

    #endregion

    #region methods

    /// <summary>
    /// Read the versions of the entry.
    /// </summary>
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        _versions = [.. Entry.GetVersions()];
    }

    private async Task KeepAsync(PasswordEntryVersion version, ActionEventArgs args)
    {
        _busy = true;
        try
        {
            await VaultService.KeepVersionAsync(Entry, version, args.CancellationToken);
            await OnKept.InvokeAsync();
        }
        catch (Exception ex)
        {
            await OnError.InvokeAsync(ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private void TogglePasswords(ActionEventArgs args)
    {
        _revealPasswords = !_revealPasswords;
    }

    private bool IsDifferent(Func<PasswordEntryVersion, string?> getField)
    {
        return _versions.Select(getField).Distinct().Skip(1).Any();
    }

    private string GetTitle(PasswordEntryVersion version)
    {
        var date = version.UpdatedAt.ToLocalTime().ToString("d MMM yyyy HH:mm:ss");
        return (version == _versions[0] ? "vaultVersionShown" : "vaultVersionOther").Translate(date);
    }

    #endregion

}

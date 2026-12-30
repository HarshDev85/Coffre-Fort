using Vault.Client.Services;

namespace Vault.Client.Components;

/// <summary>
/// Import of an encrypted backup file: the file, its passphrase and, when a vault is already stored on this
/// device, a confirmation given only once the file has been opened with that passphrase.
/// </summary>
/// <remarks>
/// After the import the vault is unlocked, and the passphrase of the file becomes the passphrase of the vault.
/// </remarks>
public partial class VaultImportPanel : LgComponentBase
{

    #region fields

    private const long MaximumImportBytes = 20 * 1024 * 1024;
    private readonly List<string> _allowedExtensions = [".enc"];
    private bool _busy;
    // The file was opened with the passphrase: the replacement waits for the confirmation
    private bool _confirming;
    // The replacement is only confirmed for the vault of this user
    private VaultUser? _confirmedUser;
    private int _entryCount;
    private int _fileInputKey;
    private string? _fileJson;
    private string _password = string.Empty;

    #endregion

    #region properties

    /// <summary>
    /// Gets or sets the vault service.
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// Gets or sets the user whose vault receives the backup; <c>null</c> when no valid name is typed yet.
    /// </summary>
    [Parameter]
    public VaultUser? User { get; set; }

    /// <summary>
    /// Gets or sets whether the user has a vault on this device: the import then replaces it, after a confirmation.
    /// </summary>
    [Parameter]
    public bool ReplacesVault { get; set; }

    /// <summary>
    /// Gets or sets the callback invoked once the backup is imported (the vault is then unlocked).
    /// </summary>
    [Parameter]
    public EventCallback OnImported { get; set; }

    private string ConfirmationText => "vaultConfirmReplacement".Translate(_entryCount);

    #endregion

    #region methods

    /// <summary>
    /// Ask to confirm again when another name is typed.
    /// </summary>
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        if (_confirming && User != _confirmedUser)
        {
            _confirming = false;
        }
    }

    private async Task ReadFileAsync(IFileListEntry[] files)
    {
        Reset();
        if (files.Length == 0)
        {
            // The file was removed from the input
            return;
        }

        if (files.Length != 1 || files[0].Size > MaximumImportBytes)
        {
            ShowWarning("#vaultImportReadError");
            return;
        }

        try
        {
            using var reader = new StreamReader(files[0].Data);
            _fileJson = await reader.ReadToEndAsync();
        }
        catch (IOException)
        {
            ShowWarning("#vaultImportReadError");
        }
    }

    /// <summary>
    /// Open the file with the passphrase before asking to confirm the replacement: a wrong passphrase is reported at once.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private async Task VerifyAsync(ActionEventArgs args)
    {
        if (!HasUser() || !HasPassphrase())
        {
            return;
        }

        _busy = true;
        try
        {
            _entryCount = await VaultService.VerifyImportAsync(_fileJson!, _password, args.CancellationToken);
            _confirmedUser = User;
            _confirming = true;
        }
        catch (Exception ex)
        {
            ShowVaultError(ex);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Import the file: directly when no vault is stored, after the confirmation otherwise.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private async Task ImportAsync(ActionEventArgs args)
    {
        if ((ReplacesVault && !_confirming) || !HasUser() || !HasPassphrase())
        {
            return;
        }

        var replaced = ReplacesVault;
        _busy = true;
        try
        {
            await VaultService.ImportAsync(User!, _fileJson!, _password, args.CancellationToken);
            Clear();
            ShowSuccess(replaced ? "#vaultReplaced" : "#vaultImported");
            await OnImported.InvokeAsync();
        }
        catch (Exception ex)
        {
            ShowVaultError(ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Cancel(ActionEventArgs args)
    {
        Clear();
    }

    private bool HasUser()
    {
        if (User is not null)
        {
            return true;
        }

        ShowWarning("#vaultUserRequired");
        return false;
    }

    private bool HasPassphrase()
    {
        if (_fileJson is not null && !string.IsNullOrWhiteSpace(_password))
        {
            return true;
        }

        ShowWarning("#vaultImportPassphraseRequired");
        return false;
    }

    /// <summary>
    /// Go back to the initial state, without selected file.
    /// </summary>
    private void Clear()
    {
        Reset();
        _fileInputKey++;
    }

    private void Reset()
    {
        _fileJson = null;
        _password = string.Empty;
        _confirming = false;
        _entryCount = 0;
    }

    private void ShowVaultError(Exception exception)
    {
        if (exception is OperationCanceledException)
        {
            return;
        }

        ShowError(VaultErrors.GetMessage(exception));
    }

    #endregion

}

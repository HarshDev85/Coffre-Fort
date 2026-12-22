using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Vault.Client.Services;

namespace Vault.Client.Pages;

/// <summary>
/// The home page of the application.
/// </summary>
[Route(ROUTE)]
public partial class Index : LgPage
{

    private const long MaximumImportBytes = 20 * 1024 * 1024;

    /// <summary>
    /// Placeholder displayed instead of a hidden password (its length is not revealed).
    /// </summary>
    private const string PASSWORD_MASK = "••••••••••••";
    private readonly List<string> _allowedExtensions = [".enc"];
    private bool _hasExistingVault;
    // The lock screen waits for the storage check: otherwise the creation form flashes before the unlock form
    private bool _vaultChecked;
    private bool _busy;
    private bool _editing;
    private bool _revealPassword;
    private bool _confirmImport;
    private readonly UnlockForm _unlockForm = new();
    private string _importPassword = string.Empty;
    private string _query = string.Empty;
    private string? _importJson;
    private PasswordEntry? _selectedEntry;
    private EntryDraft _draft = new();

    /// <summary>
    /// On small screens, indicates whether the user opened an entry (detail shown instead of the list).
    /// </summary>
    private bool _detailRequested;
    // The form focuses the password when the name is already filled (new entry from the search box)
    private bool _focusPassword;
    // Give the focus back to the search box after the next render (entry saved or edit cancelled)
    private bool _focusSearch;

    /// <summary>
    /// Gets whether an entry detail or the entry form is shown in place of the list on small screens.
    /// </summary>
    private bool IsDetailShown => _detailRequested && (_editing || _selectedEntry is not null);

    /// <summary>
    /// Gets the CSS classes of the unlocked view (list / detail split and backup frame).
    /// </summary>
    private string UnlockedCssClass => IsDetailShown ? "vault-unlocked vault-show-detail" : "vault-unlocked";
    private ICollection<PasswordEntry> VisibleEntries => VaultService.Search(_query).ToList();

    /// <summary>
    /// Gets the web address of the selected entry when it is a valid HTTP(S) URL; otherwise <c>null</c>.
    /// </summary>
    private string? EntryUri =>
        Uri.TryCreate(_selectedEntry?.Url, UriKind.Absolute, out var entryUri) &&
        (entryUri.Scheme == Uri.UriSchemeHttps || entryUri.Scheme == Uri.UriSchemeHttp)
            ? entryUri.AbsoluteUri
            : null;

    #region dependencies injections

    /// <summary>
    /// The vault business service (lock state, entries, search, import and export).
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// The storage of the encrypted vault.
    /// </summary>
    [Inject]
    public IVaultStorage VaultStorage { get; set; } = default!;

    /// <summary>
    /// The browser storage, used to download the encrypted backup file.
    /// </summary>
    [Inject]
    public IndexedDbVaultStorage IndexedDbVaultStorage { get; set; } = default!;

    #endregion

    #region URL, icon and title for this page

    /// <summary>
    /// Route to reach the page.
    /// </summary>
    private const string ROUTE = "./";

    /// <summary>
    /// Gets the URL for this page.
    /// </summary>
    /// <returns>The URL for this page.</returns>
    public static LgPageLink Link()
    {
        return LgPageLink.Create(ROUTE, "#pageHomeTitle", @IconNames.All.HouseFill);
    }

    #endregion

    #region methods

    /// <summary>
    /// Subscribe to the vault state.
    /// </summary>
    protected override void OnInitialized()
    {
        base.OnInitialized();
        VaultService.StateChanged += OnVaultStateChanged;
    }

    /// <summary>
    /// Unsubscribe from the vault state.
    /// </summary>
    /// <param name="disposing">Indicates whether managed resources are released.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VaultService.StateChanged -= OnVaultStateChanged;
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Give the focus back to the search box once the entry form is closed.
    /// </summary>
    /// <param name="firstRender">Indicates whether this is the first render of the page.</param>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);
        if (_focusSearch)
        {
            _focusSearch = false;
            await JS.FocusAsync(".vault-list-actions input");
        }
    }

    /// <summary>
    /// Method to load the content of the page.
    /// </summary>
    /// <param name="e">Contains the "CancellationToken" to manage the loading cancellation.</param>
    protected override async Task OnLoadAsync(PageLoadEventArgs e)
    {
        await base.OnLoadAsync(e);
        await SetTitleAsync(Link());
        try
        {
            _hasExistingVault = await VaultStorage.LoadAsync(e.CancellationToken) is not null;
        }
        catch (Exception ex)
        {
            ShowVaultError(ex);
        }
        finally
        {
            _vaultChecked = true;
        }
    }

    /// <summary>
    /// Unlock (or create) the vault with the master passphrase; also submitted by the Enter key.
    /// </summary>
    /// <param name="editContext">The unlock form context.</param>
    private async Task UnlockAsync(EditContext editContext)
    {
        if (_busy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_unlockForm.MasterPassword))
        {
            ShowWarning("#vaultPassphraseRequired");
            return;
        }

        var creating = !_hasExistingVault;
        if (creating && !VaultPassphrasePolicy.IsLongEnough(_unlockForm.MasterPassword))
        {
            ShowWarning("vaultErrorPassphraseTooShort".Translate(VaultPassphrasePolicy.MinimumLength));
            return;
        }

        if (creating && _unlockForm.MasterPassword != _unlockForm.Confirmation)
        {
            ShowWarning("#vaultPassphraseMismatch");
            return;
        }

        _busy = true;
        try
        {
            await VaultService.UnlockAsync(_unlockForm.MasterPassword, CancellationToken.None);
            _unlockForm.MasterPassword = string.Empty;
            _unlockForm.Confirmation = string.Empty;
            _hasExistingVault = true;
            _selectedEntry = null;
            ShowSuccess(creating ? "#vaultCreated" : "#vaultUnlocked");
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
    /// Follow the vault state: when it is locked (from the header toolbar or elsewhere), clear everything shown by the page.
    /// </summary>
    private void OnVaultStateChanged()
    {
        if (!VaultService.IsUnlocked)
        {
            ClearUnlockedState();
        }

        StateHasChanged();
    }

    /// <summary>
    /// Clear the page data that only makes sense while the vault is unlocked.
    /// </summary>
    private void ClearUnlockedState()
    {
        _query = string.Empty;
        _importJson = null;
        _confirmImport = false;
        _unlockForm.MasterPassword = string.Empty;
        _unlockForm.Confirmation = string.Empty;
        _importPassword = string.Empty;
        _draft = new();
        _selectedEntry = null;
        _editing = false;
        _detailRequested = false;
        _revealPassword = false;
    }

    private void UpdateSearch(ChangeEventArgs args)
    {
        _query = args.Value?.ToString() ?? string.Empty;
        if (_selectedEntry is not null && !VaultService.Search(_query).Any(entry => entry.Id == _selectedEntry.Id))
        {
            _selectedEntry = null;
        }
    }

    /// <summary>
    /// Select an entry of the list; its password is hidden again.
    /// </summary>
    /// <param name="entry">The selected entry.</param>
    private void SelectEntry(PasswordEntry entry)
    {
        _selectedEntry = entry;
        _detailRequested = true;
        _revealPassword = false;
        _editing = false;
    }

    private void StartNewEntry(ActionEventArgs args)
    {
        OpenNewEntry(string.Empty);
    }

    // Enter in the search box opens a new entry named after the searched text
    private void SearchKeyUp(KeyboardEventArgs args)
    {
        if (args.Key is "Enter" or "NumpadEnter")
        {
            OpenNewEntry(_query.Trim());
        }
    }

    private void OpenNewEntry(string label)
    {
        _query = string.Empty;
        _draft = new EntryDraft { Label = label };
        _focusPassword = label.Length > 0;
        _selectedEntry = null;
        _editing = true;
        _detailRequested = true;
    }

    private void StartEdit(ActionEventArgs args)
    {
        _focusPassword = false;
        if (_selectedEntry is null)
        {
            return;
        }

        _draft = new EntryDraft
        {
            Id = _selectedEntry.Id,
            Label = _selectedEntry.Label,
            Username = _selectedEntry.Username ?? string.Empty,
            Password = _selectedEntry.Password,
            Url = _selectedEntry.Url ?? string.Empty,
            Description = _selectedEntry.Description ?? string.Empty
        };
        _editing = true;
    }

    private async Task SaveEntryAsync(EditContext editContext)
    {
        _busy = true;
        try
        {
            var now = DateTimeOffset.UtcNow;
            var entry = new PasswordEntry
            {
                Id = _draft.Id ?? Guid.NewGuid(),
                Label = _draft.Label.Trim(),
                Username = EmptyToNull(_draft.Username),
                Password = _draft.Password,
                Url = EmptyToNull(_draft.Url),
                Description = EmptyToNull(_draft.Description),
                CreatedAt = now,
                UpdatedAt = now
            };

            if (_draft.Id is null)
            {
                await VaultService.AddAsync(entry);
                ShowSuccess("#vaultSaved");
            }
            else
            {
                await VaultService.UpdateAsync(entry);
                ShowSuccess("#vaultUpdated");
            }

            _selectedEntry = VaultService.Find(entry.Id);
            _editing = false;
            _focusSearch = true;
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

    private async Task DeleteEntryAsync(ActionEventArgs args)
    {
        if (_selectedEntry is null)
        {
            return;
        }

        _busy = true;
        try
        {
            await VaultService.DeleteAsync(_selectedEntry.Id, args.CancellationToken);
            _selectedEntry = null;
            _detailRequested = false;
            ShowSuccess("#vaultDeleted");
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

    private async Task ExportAsync(ActionEventArgs args)
    {
        _busy = true;
        try
        {
            var encryptedFile = await VaultService.ExportAsync(args.CancellationToken);
            await IndexedDbVaultStorage.DownloadAsync(encryptedFile, $"coffre-{DateTime.UtcNow:yyyyMMdd}.enc", args.CancellationToken);
            ShowSuccess("#vaultExported");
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

    private async Task ReadImportFileAsync(IFileListEntry[] files)
    {
        _importJson = null;
        _confirmImport = false;
        if (files.Length != 1 || files[0].Size > MaximumImportBytes)
        {
            ShowWarning("#vaultImportReadError");
            return;
        }

        try
        {
            using var reader = new StreamReader(files[0].Data);
            _importJson = await reader.ReadToEndAsync();
        }
        catch (IOException)
        {
            ShowWarning("#vaultImportReadError");
        }
    }

    /// <summary>
    /// Import a backup from the lock screen, with the passphrase typed in the unlock field; a vault already
    /// stored on this device is only replaced once the replacement is confirmed.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private async Task ImportWhileLockedAsync(ActionEventArgs args)
    {
        if (_importJson is null || (_hasExistingVault && !_confirmImport))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_unlockForm.MasterPassword))
        {
            ShowWarning("#vaultImportPassphraseRequired");
            return;
        }

        _busy = true;
        try
        {
            await VaultService.ImportAsync(_importJson, _unlockForm.MasterPassword, args.CancellationToken);
            _hasExistingVault = true;
            _selectedEntry = null;
            _importJson = null;
            _confirmImport = false;
            _unlockForm.MasterPassword = string.Empty;
            _unlockForm.Confirmation = string.Empty;
            ShowSuccess("#vaultImported");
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

    private void ArmImport(ActionEventArgs args)
    {
        _confirmImport = true;
    }

    private async Task ImportIntoUnlockedAsync(ActionEventArgs args)
    {
        if (_importJson is null || string.IsNullOrWhiteSpace(_importPassword))
        {
            ShowWarning("#vaultImportPassphraseRequired");
            return;
        }

        _busy = true;
        try
        {
            await VaultService.ImportAsync(_importJson, _importPassword, args.CancellationToken);
            _selectedEntry = null;
            _query = string.Empty;
            _importJson = null;
            _importPassword = string.Empty;
            _confirmImport = false;
            ShowSuccess("#vaultReplaced");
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

    private void CancelImport(ActionEventArgs args)
    {
        _importJson = null;
        _importPassword = string.Empty;
        _confirmImport = false;
    }

    private void CancelEdit(ActionEventArgs args)
    {
        _editing = false;
        _selectedEntry = _draft.Id is Guid id ? VaultService.Find(id) : null;
        _focusSearch = true;
    }

    /// <summary>
    /// Go back to the entry list on small screens; an entry being edited is discarded and the entry is unselected
    /// (an entry still active in the list could not be opened again).
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void BackToList(ActionEventArgs args)
    {
        if (_editing)
        {
            CancelEdit(args);
        }

        _selectedEntry = null;
        _revealPassword = false;
        _detailRequested = false;
    }

    private void TogglePassword(ActionEventArgs args)
    {
        _revealPassword = !_revealPassword;
    }

    /// <summary>
    /// Strength of the passphrase typed for a new vault.
    /// </summary>
    private PassphraseStrength Strength => VaultPassphrasePolicy.Evaluate(_unlockForm.MasterPassword);

    /// <summary>
    /// Filled part of the strength gauge (1 to 4).
    /// </summary>
    private int StrengthValue => (int)Strength + 1;

    /// <summary>
    /// Colour of the strength gauge.
    /// </summary>
    private Kind StrengthKind => Strength switch
    {
        PassphraseStrength.TooShort => Kind.Error,
        PassphraseStrength.Fair => Kind.Warning,
        _ => Kind.Success
    };

    /// <summary>
    /// CSS class of the strength text, coloured like the gauge.
    /// </summary>
    private string StrengthCssClass => Strength switch
    {
        PassphraseStrength.TooShort => "vault-strength-text text-danger",
        PassphraseStrength.Fair => "vault-strength-text text-warning",
        _ => "vault-strength-text text-success"
    };

    /// <summary>
    /// Translated text of the strength gauge.
    /// </summary>
    private string StrengthLabel => Strength switch
    {
        PassphraseStrength.TooShort => "vaultStrengthTooShort".Translate(VaultPassphrasePolicy.MinimumLength),
        PassphraseStrength.Fair => "vaultStrengthFair".Translate(),
        PassphraseStrength.Good => "vaultStrengthGood".Translate(),
        _ => "vaultStrengthStrong".Translate()
    };

    /// <summary>
    /// Show a translated error message; the exception itself is neither shown nor traced (no sensitive data in logs).
    /// </summary>
    /// <param name="exception">The exception.</param>
    private void ShowVaultError(Exception exception)
    {
        if (exception is OperationCanceledException)
        {
            return;
        }

        ShowError(VaultErrors.GetMessage(exception));
    }

    /// <summary>
    /// Format a UTC date in the local time zone of the browser.
    /// </summary>
    /// <param name="date">The UTC date.</param>
    /// <returns>The formatted local date.</returns>
    private static string FormatDate(DateTimeOffset date) => date.ToLocalTime().ToString("d MMM yyyy HH:mm");

    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Model of the unlock form.
    /// </summary>
    private sealed class UnlockForm
    {
        /// <summary>
        /// Gets or sets the master passphrase typed by the user.
        /// </summary>
        public string MasterPassword { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the master passphrase typed a second time, when a new vault is created.
        /// </summary>
        public string Confirmation { get; set; } = string.Empty;
    }

    private sealed class EntryDraft
    {
        public Guid? Id { get; set; }
        [Required(ErrorMessage = "#vaultRequired")]
        public string Label { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        [Required(ErrorMessage = "#vaultRequired")]
        public string Password { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    #endregion

}

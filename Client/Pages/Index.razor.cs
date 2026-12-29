using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using System.ComponentModel.DataAnnotations;
using Vault.Client.Services;

namespace Vault.Client.Pages;

/// <summary>
/// The home page of the application.
/// </summary>
[Route(ROUTE)]
public partial class Index : LgPage
{

    /// <summary>
    /// Placeholder displayed instead of a hidden password (its length is not revealed).
    /// </summary>
    private const string PASSWORD_MASK = "••••••••••••";
    private bool _hasExistingVault;
    // The lock screen waits for the storage check: otherwise the creation form flashes before the unlock form
    private bool _vaultChecked;
    private bool _busy;
    private bool _editing;
    private bool _revealPassword;
    private readonly UnlockForm _unlockForm = new();
    private string _query = string.Empty;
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
    /// <summary>
    /// Gets the entries that match the search; the ones with several versions to compare come first.
    /// </summary>
    private ICollection<PasswordEntry> VisibleEntries => VaultService.Search(_query).OrderBy(entry => entry.OtherVersions.Count == 0).ToList();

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
    /// The automatic lock, to explain on the lock screen why the vault is locked.
    /// </summary>
    [Inject]
    public VaultAutoLock AutoLock { get; set; } = default!;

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

    /// <summary>
    /// The clearing of the clipboard after the copy of a password.
    /// </summary>
    [Inject]
    public VaultClipboard Clipboard { get; set; } = default!;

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
        else if (_selectedEntry is not null)
        {
            // The vault may have been reloaded (changed in another tab): show the stored version of the entry
            _selectedEntry = VaultService.Find(_selectedEntry.Id);
        }

        if (_editing && _draft.Id is Guid id && VaultService.Find(id) is null)
        {
            // Deleted on another device or in another tab: what was typed can still be saved, as a new entry
            // (the identifier of a deleted entry is not used again)
            _draft.Id = null;
            _draft.WasDeleted = true;
        }

        StateHasChanged();
    }

    /// <summary>
    /// Clear the page data that only makes sense while the vault is unlocked.
    /// </summary>
    private void ClearUnlockedState()
    {
        _query = string.Empty;
        _unlockForm.MasterPassword = string.Empty;
        _unlockForm.Confirmation = string.Empty;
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
            EditedVersion = _selectedEntry.UpdatedAt,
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
                await VaultService.UpdateAsync(entry, _draft.EditedVersion);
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

    /// <summary>
    /// A version of the selected entry was chosen: show the entry as it is stored now.
    /// </summary>
    private void OnVersionKept()
    {
        _selectedEntry = _selectedEntry is null ? null : VaultService.Find(_selectedEntry.Id);
        _revealPassword = false;
        ShowSuccess("#vaultVersionKept");
    }

    /// <summary>
    /// Open the web address of the selected entry in a new browser tab, cut from the vault tab
    /// (<c>noopener</c>: the opened site cannot reach the vault page through <c>window.opener</c>).
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void OpenEntryUri(ActionEventArgs args)
    {
        if (EntryUri is { } uri)
        {
            JS.InvokeVoid("open", uri, "_blank", "noopener,noreferrer");
        }
    }

    /// <summary>
    /// The password is about to be copied: remove it from the clipboard after a delay.
    /// </summary>
    /// <param name="args">The copied value.</param>
    private async Task OnPasswordCopyAsync(ClipboardTextEventArg args)
    {
        await Clipboard.ScheduleClearAsync(args.Value);
        if (Clipboard.ClearDelay > TimeSpan.Zero)
        {
            ShowSuccess("vaultPasswordCopied".Translate(Clipboard.ClearDelay.TotalSeconds));
        }
    }

    /// <summary>
    /// The user name is about to replace the password in the clipboard: nothing to remove any more.
    /// </summary>
    /// <param name="args">The copied value.</param>
    private Task OnUsernameCopyAsync(ClipboardTextEventArg args)
    {
        return Clipboard.CancelClearAsync();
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

    /// <summary>
    /// A backup was imported: the vault is stored and unlocked, with the entries of the backup.
    /// </summary>
    private void OnImported()
    {
        _hasExistingVault = true;
        _query = string.Empty;
        _selectedEntry = null;
        _editing = false;
        _detailRequested = false;
        _unlockForm.MasterPassword = string.Empty;
        _unlockForm.Confirmation = string.Empty;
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

        if (exception is VaultException { Code: VaultErrorCode.ModifiedElsewhere })
        {
            // Another tab stored a vault: this page now shows it, or the unlock form when it was locked
            _hasExistingVault = true;
            ShowError(VaultService.IsUnlocked ? "#vaultErrorModifiedElsewhere" : "#vaultErrorModifiedElsewhereLocked");
            return;
        }

        ShowError(VaultErrors.GetMessage(exception));
    }

    /// <summary>
    /// Format a UTC date in the local time zone of the browser.
    /// </summary>
    /// <param name="date">The UTC date.</param>
    /// <returns>The formatted local date.</returns>
    private static string FormatDate(DateTimeOffset date)
    {
        return date.ToLocalTime().ToString("d MMM yyyy HH:mm");
    }

    private static string? EmptyToNull(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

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
        public bool WasDeleted { get; set; }
        public DateTimeOffset? EditedVersion { get; set; }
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

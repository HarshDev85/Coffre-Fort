using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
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
    // Identifiers of the users who have a vault on this device
    private string[] _userIds = [];
    // A vault stored before the application had users waits for the name of its user
    private bool _hasUnnamedVault;
    // The user asked to create a vault, on a device that already has some
    private bool _creating;
    // The name submitted has no vault on this device
    private VaultUser? _unknownUser;
    // The lock screen waits for the storage check: otherwise the creation form flashes before the unlock form
    private bool _vaultChecked;
    // What biometrics can do for the typed name
    private VaultBiometricsState _biometricsState;
    private bool _busy;
    private bool _editing;
    private bool _sharing;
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
    /// Gets the CSS classes of the unlocked view (list / detail split).
    /// </summary>
    private string UnlockedCssClass => IsDetailShown ? "vault-unlocked vault-show-detail" : "vault-unlocked";

    private bool HasVaults => _hasUnnamedVault || _userIds.Length > 0;

    /// <summary>
    /// Gets whether the lock screen creates a vault instead of opening one.
    /// </summary>
    private bool IsCreating => _creating || !HasVaults;

    private VaultUser? TypedUser => VaultUser.Parse(_unlockForm.UserName);

    /// <summary>
    /// Gets the title of the list, with the user of the open vault (the list replaces {0} by the number of entries).
    /// </summary>
    private string EntriesTitle => $"{"vaultEntriesTitle".Translate()} – {VaultService.User?.Name.Replace("{", "{{").Replace("}", "}}")}";

    /// <summary>
    /// Gets the entries that match the search, by name then the last added or changed first; the ones with several versions to compare come before them.
    /// </summary>
    private ICollection<PasswordEntry> VisibleEntries => VaultService.Search(_query)
        .OrderBy(entry => entry.OtherVersions.Count == 0)
        .ThenBy(entry => entry.Label, StringComparer.CurrentCultureIgnoreCase)
        .ThenByDescending(entry => entry.UpdatedAt)
        .ToList();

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
    /// Gets or sets the synchronisation, which also carries the copies sent to the other users.
    /// </summary>
    [Inject]
    public VaultSyncManager SyncManager { get; set; } = default!;

    /// <summary>
    /// The vault business service (lock state, entries, search).
    /// </summary>
    [Inject]
    public VaultService VaultService { get; set; } = default!;

    /// <summary>
    /// The automatic lock, to explain on the lock screen why the vault is locked.
    /// </summary>
    [Inject]
    public VaultAutoLock AutoLock { get; set; } = default!;

    /// <summary>
    /// The opening with the biometrics of the device.
    /// </summary>
    [Inject]
    public VaultBiometrics Biometrics { get; set; } = default!;

    /// <summary>
    /// The settings of the biometrics, for the delay shown on the lock screen.
    /// </summary>
    [Inject]
    public VaultBiometricsOptions BiometricsOptions { get; set; } = default!;

    /// <summary>
    /// The storage of the encrypted vaults and of the last name typed.
    /// </summary>
    [Inject]
    public IndexedDbVaultStorage VaultStorage { get; set; } = default!;

    /// <summary>
    /// The clearing of the clipboard after the copy of a password.
    /// </summary>
    [Inject]
    public VaultClipboard Clipboard { get; set; } = default!;

    /// <summary>
    /// The generator of passwords, for a new entry.
    /// </summary>
    [Inject]
    public PasswordGenerator PasswordGenerator { get; set; } = default!;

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
        SyncManager.Changed += StateHasChanged;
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
            SyncManager.Changed -= StateHasChanged;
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
            _unlockForm.UserName = await VaultStorage.LoadLastUserNameAsync(e.CancellationToken) ?? string.Empty;
            await RefreshUsersAsync();
            await RefreshBiometricsAsync();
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
    /// Unlock (or create) the vault of the typed user with the master passphrase; also submitted by the Enter key.
    /// </summary>
    /// <param name="editContext">The unlock form context.</param>
    private async Task UnlockAsync(EditContext editContext)
    {
        if (_busy)
        {
            return;
        }

        if (TypedUser is not { } user)
        {
            ShowWarning("#vaultUserRequired");
            return;
        }

        _busy = true;
        try
        {
            // Another tab may have stored a vault since the page was opened
            var creating = IsCreating;
            await RefreshUsersAsync();
            if (creating != IsCreating)
            {
                ShowWarning("#vaultErrorModifiedElsewhereLocked");
                return;
            }

            if (!creating && !_hasUnnamedVault && !IsKnown(user))
            {
                // Never an empty vault because of a typing error: the user decides
                _unknownUser = user;
                return;
            }

            if (!CheckPassphrase(creating))
            {
                return;
            }

            if (creating)
            {
                await VaultService.CreateAsync(user, _unlockForm.MasterPassword, CancellationToken.None);
            }
            else
            {
                await VaultService.UnlockAsync(user, _unlockForm.MasterPassword, CancellationToken.None);
                await ConfirmPassphraseAsync(user);
            }

            _selectedEntry = null;
            await OnOpenedAsync();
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
    /// Unlock the vault of the typed user after a biometric check of the device.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private async Task UnlockWithBiometricsAsync(ActionEventArgs args)
    {
        if (_busy || TypedUser is not { } user)
        {
            return;
        }

        _busy = true;
        try
        {
            await Biometrics.UnlockAsync(user);
            _selectedEntry = null;
            await OnOpenedAsync();
            ShowSuccess("#vaultUnlocked");
        }
        catch (Exception ex)
        {
            ShowVaultError(ex);
            await RefreshBiometricsAsync();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ConfirmPassphraseAsync(VaultUser user)
    {
        try
        {
            await Biometrics.ConfirmPassphraseAsync(user);
        }
        catch (VaultException)
        {
            // The vault is open: the passphrase will only be asked again sooner
        }
    }

    /// <summary>
    /// Read what biometrics can do for the typed name; on failure, only the passphrase is offered.
    /// </summary>
    private async Task RefreshBiometricsAsync()
    {
        var user = TypedUser;
        var state = VaultBiometricsState.Disabled;
        try
        {
            if (user is not null && IsKnown(user))
            {
                state = await Biometrics.GetStateAsync(user);
            }
        }
        catch (VaultException)
        {
            // The passphrase still opens the vault
        }

        if (user == TypedUser)
        {
            // Otherwise another name was typed in the meantime
            _biometricsState = state;
            StateHasChanged();
        }
    }

    private bool CheckPassphrase(bool creating)
    {
        if (string.IsNullOrWhiteSpace(_unlockForm.MasterPassword))
        {
            ShowWarning("#vaultPassphraseRequired");
            return false;
        }

        if (creating && !VaultPassphrasePolicy.IsLongEnough(_unlockForm.MasterPassword))
        {
            ShowWarning("vaultErrorPassphraseTooShort".Translate(VaultPassphrasePolicy.MinimumLength));
            return false;
        }

        if (creating && _unlockForm.MasterPassword != _unlockForm.Confirmation)
        {
            ShowWarning("#vaultPassphraseMismatch");
            return false;
        }

        return true;
    }

    /// <summary>
    /// The vault was opened, created or imported: empty the form and keep the name of its user for the next time.
    /// </summary>
    private async Task OnOpenedAsync()
    {
        _unlockForm.MasterPassword = string.Empty;
        _unlockForm.Confirmation = string.Empty;
        _creating = false;
        _unknownUser = null;
        try
        {
            await RefreshUsersAsync();
            if (TypedUser is { } user)
            {
                _unlockForm.UserName = user.Name;
                await VaultStorage.SaveLastUserNameAsync(user.Name);
            }
        }
        catch (VaultException)
        {
            // The vault is open: its name will only have to be typed again
        }
    }

    private async Task RefreshUsersAsync()
    {
        _userIds = await VaultStorage.ListUserIdsAsync();
        _hasUnnamedVault = await VaultStorage.LoadUnnamedAsync() is not null;
    }

    private bool IsKnown(VaultUser? user)
    {
        return user is not null && _userIds.Contains(user.Id);
    }

    private Task OnUserNameChanged(ChangeEventArgs args)
    {
        _unknownUser = null;
        // The name of an existing vault is typed: open it instead of creating one
        _creating = _creating && !IsKnown(TypedUser);
        return RefreshBiometricsAsync();
    }

    private void StartCreation(ActionEventArgs args)
    {
        _unknownUser = null;
        _creating = true;
    }

    private void CancelCreation(ActionEventArgs args)
    {
        _creating = false;
        _unlockForm.MasterPassword = string.Empty;
        _unlockForm.Confirmation = string.Empty;
    }

    /// <summary>
    /// Follow the vault state: when it is locked (from the header toolbar or elsewhere), clear everything shown by the page.
    /// </summary>
    private void OnVaultStateChanged()
    {
        if (!VaultService.IsUnlocked)
        {
            ClearUnlockedState();
            // Enabled, disabled or made useless by a new passphrase while the vault was open. The former state is shown
            // until then: the passphrase must not take the focus, and open the keyboard of a phone, when it is not needed
            _ = RefreshBiometricsAsync();
        }
        else
        {
            // Renamed, here or on another device: the lock screen must open the vault with the new name
            var user = VaultService.User!;
            _userIds = [.. _userIds.Where(id => id != TypedUser?.Id).Append(user.Id).Distinct()];
            _unlockForm.UserName = user.Name;
            // The vault may have been reloaded (changed in another tab): show the stored version of the entry
            _selectedEntry = _selectedEntry is null ? null : VaultService.Find(_selectedEntry.Id);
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
        _sharing = false;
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
        OpenNewEntry(new EntryDraft());
    }

    // Enter in the search box opens a new entry named after the searched text; nothing happens when the box is empty
    private void SearchKeyUp(KeyboardEventArgs args)
    {
        if (args.Key is "Enter" or "NumpadEnter" && !string.IsNullOrWhiteSpace(_query))
        {
            OpenNewEntry(new EntryDraft { Label = _query.Trim() });
        }
    }

    /// <summary>
    /// Open a new entry filled with the selected one, except its password: each account must have its own.
    /// </summary>
    /// <param name="args">The action arguments.</param>
    private void StartNewFromEntry(ActionEventArgs args)
    {
        if (_selectedEntry is null)
        {
            return;
        }

        OpenNewEntry(new EntryDraft
        {
            SourceId = _selectedEntry.Id,
            Label = _selectedEntry.Label,
            Username = _selectedEntry.Username ?? string.Empty,
            Url = _selectedEntry.Url ?? string.Empty,
            Description = _selectedEntry.Description ?? string.Empty
        });
    }

    private void OpenNewEntry(EntryDraft draft)
    {
        _query = string.Empty;
        _draft = draft;
        _focusPassword = draft.Label.Length > 0;
        _selectedEntry = null;
        _revealPassword = false;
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

    /// <summary>
    /// Fill the password of a new entry with a generated one.
    /// </summary>
    /// <param name="editContext">The form, told of the change: a message about the empty field must go away.</param>
    private void GeneratePassword(EditContext editContext)
    {
        _draft.Password = PasswordGenerator.Generate();
        editContext.NotifyFieldChanged(editContext.Field(nameof(EntryDraft.Password)));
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
    /// Show the entry received from another user, unless another one is being typed.
    /// </summary>
    /// <param name="entryId">The identifier of the entry.</param>
    private void OnShareAccepted(Guid entryId)
    {
        if (!_editing && VaultService.Find(entryId) is { } entry)
        {
            SelectEntry(entry);
        }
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

    /// <summary>
    /// A backup was imported: the vault is stored and unlocked, with the entries of the backup.
    /// </summary>
    private Task OnImportedAsync()
    {
        _query = string.Empty;
        _selectedEntry = null;
        _editing = false;
        _detailRequested = false;
        return OnOpenedAsync();
    }

    private void CancelEdit(ActionEventArgs args)
    {
        _editing = false;
        _selectedEntry = (_draft.Id ?? _draft.SourceId) is Guid id ? VaultService.Find(id) : null;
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
        // An emptied Lagoon field gives null instead of an empty text

        /// <summary>
        /// Gets or sets the first name typed by the user.
        /// </summary>
        [AllowNull]
        public string UserName { get; set => field = value ?? string.Empty; } = string.Empty;

        /// <summary>
        /// Gets or sets the master passphrase typed by the user.
        /// </summary>
        [AllowNull]
        public string MasterPassword { get; set => field = value ?? string.Empty; } = string.Empty;

        /// <summary>
        /// Gets or sets the master passphrase typed a second time, when a new vault is created.
        /// </summary>
        [AllowNull]
        public string Confirmation { get; set => field = value ?? string.Empty; } = string.Empty;
    }

    private sealed class EntryDraft
    {
        public Guid? Id { get; set; }
        // The entry whose fields were copied into a new one, shown again when the creation is cancelled
        public Guid? SourceId { get; set; }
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

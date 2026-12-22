using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components.Forms;
using Vault.Web.Services;

namespace Vault.Web.Pages;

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
    private bool _isUnlocked;
    private bool _busy;
    private bool _editing;
    private bool _revealPassword;
    private bool _confirmImport;
    private string _masterPassword = string.Empty;
    private string _importPassword = string.Empty;
    private string _query = string.Empty;
    private string? _importJson;
    private PasswordEntry? _selectedEntry;
    private EntryDraft _draft = new();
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
    }

    private async Task UnlockAsync(ActionEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(_masterPassword))
        {
            ShowWarning("#vaultPassphraseRequired");
            return;
        }

        _busy = true;
        try
        {
            await VaultService.UnlockAsync(_masterPassword, args.CancellationToken);
            _isUnlocked = true;
            _masterPassword = string.Empty;
            _selectedEntry = VaultService.Search(string.Empty).FirstOrDefault();
            ShowSuccess(_hasExistingVault ? "#vaultUnlocked" : "#vaultCreated");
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

    private void Lock(ActionEventArgs args)
    {
        VaultService.Lock();
        _isUnlocked = false;
        _masterPassword = string.Empty;
        _importPassword = string.Empty;
        _draft = new();
        _selectedEntry = null;
        _editing = false;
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
        _revealPassword = false;
        _editing = false;
    }

    private void StartNewEntry(ActionEventArgs args)
    {
        _query = string.Empty;
        _draft = new();
        _selectedEntry = null;
        _editing = true;
    }

    private void StartEdit(ActionEventArgs args)
    {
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

    private async Task ImportWhileLockedAsync(ActionEventArgs args)
    {
        if (_importJson is null || string.IsNullOrWhiteSpace(_masterPassword))
        {
            ShowWarning("#vaultImportPassphraseRequired");
            return;
        }

        _busy = true;
        try
        {
            await VaultService.ImportAsync(_importJson, _masterPassword, args.CancellationToken);
            _isUnlocked = true;
            _hasExistingVault = true;
            _selectedEntry = VaultService.Search(string.Empty).FirstOrDefault();
            _importJson = null;
            _masterPassword = string.Empty;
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
            _selectedEntry = VaultService.Search(string.Empty).FirstOrDefault();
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

        ShowError(VaultErrors.GetMessageKey(exception));
    }

    /// <summary>
    /// Format a UTC date in the local time zone of the browser.
    /// </summary>
    /// <param name="date">The UTC date.</param>
    /// <returns>The formatted local date.</returns>
    private static string FormatDate(DateTimeOffset date) => date.ToLocalTime().ToString("d MMM yyyy HH:mm");

    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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

using System.Text.Json;

namespace Vault.Core;

public sealed class VaultService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IVaultStorage _storage;
    private readonly ICryptoService _crypto;
    private readonly int _iterations;
    private List<PasswordEntry>? _entries;
    private string? _masterPassword;

    public VaultService(IVaultStorage storage, ICryptoService crypto, VaultEncryptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(crypto);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Iterations < VaultEncryptionDefaults.MinimumIterations || options.Iterations > 5_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Le nombre d’itérations doit être compris entre 600 000 et 5 000 000.");
        }

        _storage = storage;
        _crypto = crypto;
        _iterations = options.Iterations;
    }

    public bool IsUnlocked => _entries is not null && _masterPassword is not null;

    public IReadOnlyList<PasswordEntry> Search(string? query)
    {
        EnsureUnlocked();
        return PasswordEntrySearch.Filter(_entries!, query);
    }

    public PasswordEntry? Find(Guid id)
    {
        EnsureUnlocked();
        return _entries!.FirstOrDefault(entry => entry.Id == id);
    }

    public async Task UnlockAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var encryptedFile = await _storage.LoadAsync(cancellationToken);
        if (encryptedFile is null)
        {
            _entries = [];
            _masterPassword = password;
            return;
        }

        var plaintext = await _crypto.DecryptAsync(encryptedFile, password, cancellationToken);
        var entries = JsonSerializer.Deserialize<List<PasswordEntry>>(plaintext, JsonOptions)
            ?? throw new InvalidDataException("Le coffre déchiffré est invalide.");
        ValidateEntries(entries);
        _entries = entries;
        _masterPassword = password;
    }

    public async Task AddAsync(PasswordEntry entry, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        ValidateEntry(entry);
        if (_entries!.Any(existing => existing.Id == entry.Id))
        {
            throw new InvalidOperationException("Une fiche avec cet identifiant existe déjà.");
        }

        var now = DateTimeOffset.UtcNow;
        var storedEntry = entry with { CreatedAt = now, UpdatedAt = now };
        _entries.Add(storedEntry);
        try
        {
            await SaveAsync(cancellationToken);
        }
        catch
        {
            _entries.Remove(storedEntry);
            throw;
        }
    }

    public async Task UpdateAsync(PasswordEntry entry, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        ValidateEntry(entry);
        var index = _entries!.FindIndex(existing => existing.Id == entry.Id);
        if (index < 0)
        {
            throw new KeyNotFoundException("La fiche à modifier est introuvable.");
        }

        var previousEntry = _entries[index];
        _entries[index] = entry with
        {
            CreatedAt = previousEntry.CreatedAt,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        try
        {
            await SaveAsync(cancellationToken);
        }
        catch
        {
            _entries[index] = previousEntry;
            throw;
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureUnlocked();
        var previousEntries = _entries!.ToList();
        _entries.RemoveAll(entry => entry.Id == id);
        try
        {
            await SaveAsync(cancellationToken);
        }
        catch
        {
            _entries = previousEntries;
            throw;
        }
    }

    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        await SaveAsync(cancellationToken);
        return await _storage.LoadAsync(cancellationToken)
            ?? throw new InvalidOperationException("Le coffre chiffré est indisponible.");
    }

    public async Task ImportAsync(string encryptedFileJson, string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFileJson);

        var plaintext = await _crypto.DecryptAsync(encryptedFileJson, password, cancellationToken);
        var entries = JsonSerializer.Deserialize<List<PasswordEntry>>(plaintext, JsonOptions)
            ?? throw new InvalidDataException("Le coffre importé est invalide.");
        ValidateEntries(entries);

        await _storage.SaveAsync(encryptedFileJson, cancellationToken);
        _entries = entries;
        _masterPassword = password;
    }

    public void Lock()
    {
        _entries = null;
        _masterPassword = null;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        EnsureUnlocked();
        var plaintext = JsonSerializer.Serialize(_entries, JsonOptions);
        var encryptedFile = await _crypto.EncryptAsync(
            plaintext,
            _masterPassword!,
            DateTimeOffset.UtcNow,
            _iterations,
            cancellationToken: cancellationToken);
        await _storage.SaveAsync(encryptedFile, cancellationToken);
    }

    private void EnsureUnlocked()
    {
        if (!IsUnlocked)
        {
            throw new InvalidOperationException("Le coffre est verrouillé.");
        }
    }

    private static void ValidateEntries(IEnumerable<PasswordEntry> entries)
    {
        var ids = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            ValidateEntry(entry);
            if (!ids.Add(entry.Id))
            {
                throw new InvalidDataException("Le coffre contient des identifiants en double.");
            }
        }
    }

    private static void ValidateEntry(PasswordEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Label);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Password);
        if (entry.Id == Guid.Empty || entry.CreatedAt.Offset != TimeSpan.Zero || entry.UpdatedAt.Offset != TimeSpan.Zero)
        {
            throw new InvalidDataException("Une fiche contient des métadonnées invalides.");
        }
    }
}
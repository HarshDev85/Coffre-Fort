using System.Text.Json;

namespace Vault.Core;

/// <summary>
/// The decrypted content of a vault file: <c>{ "version": 5, "entries": [...], "deleted": [...], "user": {...}, "sharing": {...} }</c>.
/// </summary>
/// <remarks>
/// Version 4 does not know the sharing between users, version 3 does not know the renaming of the user, version 2 does not know the previous dates nor the other versions of an entry, version 1 has no deleted entries, and
/// the first files only hold the bare list of entries: they are still read, and written in the current form at the next save.
/// The version must be increased as soon as something is added to the content: an application that does not know it
/// would lose it at its next save, so it refuses a newer version instead.
/// </remarks>
/// <param name="Version">The version of the content.</param>
/// <param name="Entries">The entries.</param>
/// <param name="Deleted">The traces of the deleted entries.</param>
/// <param name="User">The name given to the user by the last renaming; <c>null</c> when there was none.</param>
/// <param name="Sharing">The keys of the user and the known people; <c>null</c> before the first exchange.</param>
internal sealed record VaultPayload(int Version, List<PasswordEntry> Entries, List<DeletedEntry> Deleted, VaultUserName? User = null, VaultShareState? Sharing = null)
{
    /// <summary>The version written by this application, and the highest one it can read.</summary>
    public const int CurrentVersion = 5;

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Get the content of a new vault.
    /// </summary>
    /// <returns>A content without entries, in the current version.</returns>
    public static VaultPayload CreateEmpty()
    {
        return new VaultPayload(CurrentVersion, [], []);
    }

    /// <summary>
    /// Write the content.
    /// </summary>
    /// <returns>The content to encrypt.</returns>
    public string Serialize()
    {
        return JsonSerializer.Serialize(this, _jsonOptions);
    }

    /// <summary>
    /// Read a decrypted content, in the current form or in a previous one.
    /// </summary>
    /// <param name="plaintext">The decrypted content.</param>
    /// <returns>The content in the current version; the entries and the deletions are not validated.</returns>
    /// <exception cref="VaultException">The content is invalid, or was written by a newer application.</exception>
    public static VaultPayload Deserialize(string plaintext)
    {
        try
        {
            using var document = JsonDocument.Parse(plaintext);
            var root = document.RootElement;
            var content = root.ValueKind == JsonValueKind.Array
                ? new VaultPayload(CurrentVersion, root.Deserialize<List<PasswordEntry>>(_jsonOptions)!, [])
                : DeserializeVersioned(root);
            // A missing or null list is not reported by the JSON reader
            return content is { Entries: not null, Deleted: not null }
                ? content
                : throw new VaultException(VaultErrorCode.InvalidContent);
        }
        catch (JsonException ex)
        {
            throw new VaultException(VaultErrorCode.InvalidContent, ex);
        }
    }

    private static VaultPayload? DeserializeVersioned(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out var property) ||
            property.ValueKind != JsonValueKind.Number ||
            !property.TryGetInt32(out var version) ||
            version < 1)
        {
            throw new VaultException(VaultErrorCode.InvalidContent);
        }

        // Checked before reading the entries: their form may have changed
        if (version > CurrentVersion)
        {
            throw new VaultException(VaultErrorCode.NewerContent);
        }

        var content = root.Deserialize<VaultPayload>(_jsonOptions);
        return content! with { Version = CurrentVersion, Deleted = version == 1 ? [] : content.Deleted, User = version < 4 ? null : content.User, Sharing = version < 5 ? null : content.Sharing };
    }
}

using System.Text.Json;

namespace Vault.Core;

/// <summary>
/// The decrypted content of a vault file: <c>{ "version": 1, "entries": [...] }</c>.
/// </summary>
/// <remarks>
/// The first files hold the bare list of entries: they are still read, and written in the current form at the next save.
/// The version must be increased as soon as something is added to the content: an application that does not know it
/// would lose it at its next save, so it refuses a newer version instead.
/// </remarks>
/// <param name="Version">The version of the content.</param>
/// <param name="Entries">The entries.</param>
internal sealed record VaultPayload(int Version, List<PasswordEntry>? Entries)
{
    /// <summary>The version written by this application, and the highest one it can read.</summary>
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Write the entries in the current form.
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <returns>The content to encrypt.</returns>
    public static string Serialize(List<PasswordEntry> entries)
    {
        return JsonSerializer.Serialize(new VaultPayload(CurrentVersion, entries), _jsonOptions);
    }

    /// <summary>
    /// Read the entries of a decrypted content, in the current form or in the first one (bare list).
    /// </summary>
    /// <param name="plaintext">The decrypted content.</param>
    /// <returns>The entries, not validated.</returns>
    /// <exception cref="VaultException">The content is invalid, or was written by a newer application.</exception>
    public static List<PasswordEntry> Deserialize(string plaintext)
    {
        try
        {
            using var document = JsonDocument.Parse(plaintext);
            var root = document.RootElement;
            var entries = root.ValueKind == JsonValueKind.Array
                ? root.Deserialize<List<PasswordEntry>>(_jsonOptions)
                : DeserializeVersioned(root);
            return entries ?? throw new VaultException(VaultErrorCode.InvalidContent);
        }
        catch (JsonException ex)
        {
            throw new VaultException(VaultErrorCode.InvalidContent, ex);
        }
    }

    private static List<PasswordEntry>? DeserializeVersioned(JsonElement root)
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

        return root.Deserialize<VaultPayload>(_jsonOptions)?.Entries;
    }
}

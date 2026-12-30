using System.Text.Json;

namespace Vault.Tests.Core;

public sealed class VaultPayloadTests
{
    private const string EntryJson = """
        {"id":"0b9f0d0e-6a44-4a53-9d3c-3f1d8f4f7c11","label":"Mail","username":"user@example.test","password":"throwaway","url":null,"description":null,"createdAt":"2026-01-01T00:00:00+00:00","updatedAt":"2026-01-02T00:00:00+00:00"}
        """;

    [Fact]
    public async Task A_vault_is_stored_with_the_version_of_its_content()
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();

        await NewVault(storage).UnlockAsync(TestCryptoService.Passphrase, cancellationToken);

        Assert.Equal("""{"version":5,"entries":[],"deleted":[],"user":null,"sharing":null}""", TestCryptoService.Unseal((await storage.LoadAsync(cancellationToken))!));
    }

    [Theory]
    [InlineData("[ENTRY]")]
    [InlineData("""{"version":1,"entries":[ENTRY]}""")]
    [InlineData("""{"version":2,"entries":[ENTRY],"deleted":[]}""")]
    [InlineData("""{"version":3,"entries":[ENTRY],"deleted":[]}""")]
    [InlineData("""{"version":4,"entries":[ENTRY],"deleted":[],"user":null}""")]
    [InlineData("""{"version":5,"entries":[ENTRY],"deleted":[],"user":null,"sharing":null}""")]
    public async Task Every_form_is_read_and_saved_in_the_current_one(string content)
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        await storage.SaveAsync(TestCryptoService.Seal(content.Replace("ENTRY", EntryJson, StringComparison.Ordinal)), cancellationToken);
        var vault = NewVault(storage);

        await vault.UnlockAsync(TestCryptoService.Passphrase, cancellationToken);
        var entry = Assert.Single(vault.Search(null));
        Assert.Equal("Mail", entry.Label);
        Assert.Equal("throwaway", entry.Password);

        // An export saves the vault first
        using var saved = JsonDocument.Parse(TestCryptoService.Unseal(await vault.ExportAsync(cancellationToken)));
        Assert.Equal(5, saved.RootElement.GetProperty("version").GetInt32());
        var savedEntry = Assert.Single(saved.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(EntryJson.Replace("}", ",\"previousDates\":[],\"otherVersions\":[]}", StringComparison.Ordinal), savedEntry.GetRawText().Replace("\\u002B", "+", StringComparison.Ordinal));
        Assert.Empty(saved.RootElement.GetProperty("deleted").EnumerateArray());
    }

    [Theory]
    [InlineData("""{"version":6,"entries":[],"deleted":[]}""", VaultErrorCode.NewerContent)]
    [InlineData("""{"version":6,"items":{}}""", VaultErrorCode.NewerContent)]
    [InlineData("""{"version":0,"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":"1","entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":1.5,"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":1}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":1,"entries":[null]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":2,"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":2,"entries":[],"deleted":[null]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":2,"entries":[],"deleted":[{"id":"00000000-0000-0000-0000-000000000000","deletedAt":"2026-01-01T00:00:00Z"}]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":2,"entries":[],"deleted":[{"id":"0b9f0d0e-6a44-4a53-9d3c-3f1d8f4f7c11","deletedAt":"2026-01-01T00:00:00+02:00"}]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":2,"entries":[ENTRY],"deleted":[{"id":"0b9f0d0e-6a44-4a53-9d3c-3f1d8f4f7c11","deletedAt":"2026-01-03T00:00:00Z"}]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":3,"entries":[],"deleted":[{"id":"0b9f0d0e-6a44-4a53-9d3c-3f1d8f4f7c11","deletedAt":"2026-01-01T00:00:00Z","previousDates":null}]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":3,"entries":[{"id":"0b9f0d0e-6a44-4a53-9d3c-3f1d8f4f7c11","label":"Mail","password":"p","createdAt":"2026-01-01T00:00:00Z","updatedAt":"2026-01-01T00:00:00Z","otherVersions":[null]}],"deleted":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":3,"entries":[{"id":"0b9f0d0e-6a44-4a53-9d3c-3f1d8f4f7c11","label":"Mail","password":"p","createdAt":"2026-01-01T00:00:00Z","updatedAt":"2026-01-01T00:00:00Z","previousDates":["2026-01-01T00:00:00+02:00"]}],"deleted":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":4,"entries":[],"deleted":[],"user":{"name":" ? ","changedAt":"2026-01-01T00:00:00Z"}}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":4,"entries":[],"deleted":[],"user":{"changedAt":"2026-01-01T00:00:00Z"}}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":4,"entries":[],"deleted":[],"user":{"name":"Camille","changedAt":"2026-01-01T00:00:00+02:00"}}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":5,"entries":[],"deleted":[],"sharing":{"keys":null}}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":5,"entries":[],"deleted":[],"sharing":{"keys":null,"confirmed":[null]}}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":5,"entries":[],"deleted":[],"sharing":{"keys":{"encryptionKey":"a","encryptionPrivateKey":"b","signingKey":"c","signingPrivateKey":"d","createdAt":"2026-01-01T00:00:00Z"},"confirmed":[]}}""", VaultErrorCode.InvalidContent)]
    [InlineData("null", VaultErrorCode.InvalidContent)]
    [InlineData("not json", VaultErrorCode.InvalidContent)]
    public async Task An_unreadable_content_is_refused_and_kept(string content, VaultErrorCode code)
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var file = TestCryptoService.Seal(content.Replace("ENTRY", EntryJson, StringComparison.Ordinal));
        await storage.SaveAsync(file, cancellationToken);
        var vault = NewVault(storage);

        var exception = await Assert.ThrowsAsync<VaultException>(() => vault.UnlockAsync(TestCryptoService.Passphrase, cancellationToken));

        Assert.Equal(code, exception.Code);
        Assert.False(vault.IsUnlocked);
        Assert.Equal(file, await storage.LoadAsync(cancellationToken));
    }

    private static VaultService NewVault(MemoryVaultStorage storage)
    {
        return new VaultService(storage, new TestCryptoService(), new VaultEncryptionOptions());
    }
}

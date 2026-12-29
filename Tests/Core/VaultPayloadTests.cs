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

        Assert.Equal("""{"version":1,"entries":[]}""", TestCryptoService.Unseal((await storage.LoadAsync(cancellationToken))!));
    }

    [Theory]
    [InlineData("[ENTRY]")]
    [InlineData("""{"version":1,"entries":[ENTRY]}""")]
    public async Task Both_forms_are_read_and_saved_in_the_current_one(string content)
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
        Assert.Equal(1, saved.RootElement.GetProperty("version").GetInt32());
        var savedEntry = Assert.Single(saved.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(EntryJson, savedEntry.GetRawText().Replace("\\u002B", "+", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"version":2,"entries":[]}""", VaultErrorCode.NewerContent)]
    [InlineData("""{"version":2,"items":{}}""", VaultErrorCode.NewerContent)]
    [InlineData("""{"version":0,"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":"1","entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":1.5,"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"entries":[]}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":1}""", VaultErrorCode.InvalidContent)]
    [InlineData("""{"version":1,"entries":[null]}""", VaultErrorCode.InvalidContent)]
    [InlineData("null", VaultErrorCode.InvalidContent)]
    [InlineData("not json", VaultErrorCode.InvalidContent)]
    public async Task An_unreadable_content_is_refused_and_kept(string content, VaultErrorCode code)
    {
        var cancellationToken = Xunit.TestContext.Current.CancellationToken;
        var storage = new MemoryVaultStorage();
        var file = TestCryptoService.Seal(content);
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

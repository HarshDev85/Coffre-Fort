namespace Vault.Tests.Core;

public sealed class PasswordEntrySearchTests
{
    [Fact]
    public void Filter_is_case_and_accent_insensitive_across_allowed_fields()
    {
        var entries = new[]
        {
            CreateEntry("Café personnel"),
            CreateEntry("Autre", username: "ALICE@example.test"),
            CreateEntry("Site", url: "https://exemple.test"),
            CreateEntry("Note", description: "Réseau privé")
        };

        Assert.Equal("Café personnel", Assert.Single(PasswordEntrySearch.Filter(entries, "CAFE")).Label);
        Assert.Equal("Autre", Assert.Single(PasswordEntrySearch.Filter(entries, "alice")).Label);
        Assert.Equal("Site", Assert.Single(PasswordEntrySearch.Filter(entries, "EXEMPLE.TEST")).Label);
        Assert.Equal("Note", Assert.Single(PasswordEntrySearch.Filter(entries, "reseau prive")).Label);
    }

    [Fact]
    public void Filter_never_searches_password()
    {
        var entry = CreateEntry("Email", password: "unique-password-search-term");

        Assert.Empty(PasswordEntrySearch.Filter([entry], "unique-password-search-term"));
    }

    [Fact]
    public void Filter_returns_all_entries_for_an_empty_query()
    {
        var entries = new[] { CreateEntry("One"), CreateEntry("Two") };

        Assert.Equal(2, PasswordEntrySearch.Filter(entries, " ").Count);
    }

    private static PasswordEntry CreateEntry(
        string label,
        string? username = null,
        string? url = null,
        string? description = null,
        string password = "unrelated-secret")
    {
        var now = DateTimeOffset.UtcNow;
        return new PasswordEntry
        {
            Id = Guid.NewGuid(),
            Label = label,
            Username = username,
            Password = password,
            Url = url,
            Description = description,
            CreatedAt = now,
            UpdatedAt = now
        };
    }
}

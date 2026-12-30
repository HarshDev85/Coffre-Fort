namespace Vault.Tests.Core;

public sealed class PasswordGeneratorTests
{
    private const int Draws = 300;

    [Fact]
    public void Default_password_is_long_and_holds_every_kind_of_characters()
    {
        Assert.All(Generate(new()), password =>
        {
            Assert.Equal(PasswordGeneratorOptions.DefaultLength, password.Length);
            Assert.Contains(password, char.IsAsciiLetterLower);
            Assert.Contains(password, char.IsAsciiLetterUpper);
            Assert.Contains(password, char.IsAsciiDigit);
            Assert.Contains(password, PasswordGeneratorOptions.DefaultSymbols.Contains);
            Assert.DoesNotContain(password, "Il1Oo0".Contains);
        });
    }

    [Fact]
    public void Every_password_is_different()
    {
        Assert.Equal(Draws, Generate(new()).Distinct().Count());
    }

    [Fact]
    public void Shortest_password_still_holds_every_kind()
    {
        var options = new PasswordGeneratorOptions { Length = PasswordGeneratorOptions.MinimumLength, Symbols = "-" };

        Assert.All(Generate(options), password =>
        {
            Assert.Equal(PasswordGeneratorOptions.MinimumLength, password.Length);
            Assert.Contains('-', password);
            Assert.Contains(password, char.IsAsciiDigit);
        });
    }

    [Fact]
    public void Only_the_chosen_kinds_are_used()
    {
        var options = new PasswordGeneratorOptions { Uppercase = false, Digits = false, Symbols = string.Empty };

        Assert.All(Generate(options), password => Assert.All(password, character => Assert.True(char.IsAsciiLetterLower(character))));
    }

    [Fact]
    public void Similar_characters_are_used_when_accepted()
    {
        var characters = string.Concat(Generate(new() { AvoidSimilarCharacters = false }));

        Assert.All("Il1Oo0", character => Assert.Contains(character, characters));
    }

    [Theory]
    [InlineData(6, 6)]
    [InlineData(0, PasswordGeneratorOptions.MinimumLength)]
    [InlineData(1000, PasswordGeneratorOptions.MaximumLength)]
    public void Chosen_length_is_used_within_the_limits(int length, int expected)
    {
        Assert.Equal(expected, new PasswordGenerator(new() { Length = length }).Generate().Length);
    }

    [Fact]
    public void Letters_and_digits_are_used_when_every_kind_is_refused()
    {
        var options = new PasswordGeneratorOptions { Lowercase = false, Uppercase = false, Digits = false, Symbols = " é\n" };

        Assert.All(Generate(options), password => Assert.All(password, character => Assert.True(char.IsAsciiLetterOrDigit(character))));
    }

    private static List<string> Generate(PasswordGeneratorOptions options)
    {
        var generator = new PasswordGenerator(options);
        return [.. Enumerable.Range(0, Draws).Select(_ => generator.Generate())];
    }
}

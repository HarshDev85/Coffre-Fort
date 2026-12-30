namespace Vault.Tests.Core;

public sealed class VaultPassphrasePolicyTests
{
    private static readonly int _minimum = VaultPassphrasePolicy.MinimumLength;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void An_empty_passphrase_is_too_short(string? passphrase)
    {
        Assert.Equal(PassphraseStrength.TooShort, VaultPassphrasePolicy.Evaluate(passphrase));
    }

    [Fact]
    public void A_passphrase_under_the_minimum_length_is_too_short()
    {
        Assert.Equal(PassphraseStrength.TooShort, VaultPassphrasePolicy.Evaluate(new string('a', _minimum - 1)));
        Assert.Equal(PassphraseStrength.Fair, VaultPassphrasePolicy.Evaluate(new string('a', _minimum)));
    }

    [Fact]
    public void Strength_depends_on_length_and_kinds_of_characters()
    {
        // One kind of characters: fair until the strong length
        Assert.Equal(PassphraseStrength.Fair, VaultPassphrasePolicy.Evaluate(OneKind(VaultPassphrasePolicy.StrongLength - 1)));
        Assert.Equal(PassphraseStrength.Strong, VaultPassphrasePolicy.Evaluate(OneKind(VaultPassphrasePolicy.StrongLength)));

        // Two kinds: good from the good length
        Assert.Equal(PassphraseStrength.Fair, VaultPassphrasePolicy.Evaluate(TwoKinds(VaultPassphrasePolicy.GoodLength - 1)));
        Assert.Equal(PassphraseStrength.Good, VaultPassphrasePolicy.Evaluate(TwoKinds(VaultPassphrasePolicy.GoodLength)));
        Assert.Equal(PassphraseStrength.Good, VaultPassphrasePolicy.Evaluate(TwoKinds(VaultPassphrasePolicy.MixedStrongLength)));

        // Three kinds: strong from the mixed strong length
        Assert.Equal(PassphraseStrength.Good, VaultPassphrasePolicy.Evaluate(ThreeKinds(VaultPassphrasePolicy.MixedStrongLength - 1)));
        Assert.Equal(PassphraseStrength.Strong, VaultPassphrasePolicy.Evaluate(ThreeKinds(VaultPassphrasePolicy.MixedStrongLength)));
    }

    [Fact]
    public void Strength_thresholds_follow_the_minimum_length()
    {
        Assert.True(VaultPassphrasePolicy.MinimumLength < VaultPassphrasePolicy.GoodLength);
        Assert.True(VaultPassphrasePolicy.GoodLength < VaultPassphrasePolicy.MixedStrongLength);
        Assert.True(VaultPassphrasePolicy.MixedStrongLength < VaultPassphrasePolicy.StrongLength);
    }

    private static string OneKind(int length)
    {
        return new('a', length);
    }

    private static string TwoKinds(int length)
    {
        return "A" + new string('a', length - 1);
    }

    private static string ThreeKinds(int length)
    {
        return "A1" + new string('a', length - 2);
    }

    [Fact]
    public void Length_counts_characters_as_the_user_sees_them()
    {
        // Letters plus one emoji (two UTF-16 code units) that counts as a single character
        var passphrase = new string('a', _minimum - 1) + "\U0001F511";

        Assert.Equal(_minimum, VaultPassphrasePolicy.Length(passphrase));
        Assert.True(VaultPassphrasePolicy.IsLongEnough(passphrase));
        Assert.False(VaultPassphrasePolicy.IsLongEnough(new string('a', _minimum - 1)));
    }
}

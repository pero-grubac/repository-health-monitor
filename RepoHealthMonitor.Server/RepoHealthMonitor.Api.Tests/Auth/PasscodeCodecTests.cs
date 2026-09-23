using System.Text.RegularExpressions;
using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Tests.Auth;

public class PasscodeCodecTests
{
    [Fact]
    public void GeneratedCodes_HaveTheFriendlyFormat()
    {
        // 4 groups of 4, from the alphabet without 0, O, 1, I, L.
        Assert.Matches(new Regex("^[A-HJKMNP-Z2-9]{4}(-[A-HJKMNP-Z2-9]{4}){3}$"), PasscodeCodec.Generate());
    }

    [Fact]
    public void GeneratedCodes_NeverUseLookAlikeCharacters()
    {
        var chars = string.Concat(Enumerable.Range(0, 500).Select(_ => PasscodeCodec.Generate()));

        foreach (var forbidden in "01ILO")
            Assert.DoesNotContain(forbidden, chars);
    }

    [Fact]
    public void GeneratedCodes_AreUnique()
    {
        var codes = Enumerable.Range(0, 5000).Select(_ => PasscodeCodec.Generate()).ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    [Fact]
    public void GeneratedCodes_UseTheWholeAlphabet_SoNoCharacterIsFavoured()
    {
        var counts = string.Concat(Enumerable.Range(0, 3000).Select(_ => PasscodeCodec.Generate()))
            .Where(char.IsLetterOrDigit)
            .GroupBy(c => c)
            .ToDictionary(g => g.Key, g => g.Count());

        // 48,000 characters over 31 symbols is about 1,548 each. A biased generator would drift far from that.
        Assert.Equal(PasscodeCodec.Alphabet.Length, counts.Count);
        Assert.All(counts.Values, n => Assert.InRange(n, 1300, 1800));
    }

    [Fact]
    public void AGeneratedCode_AlwaysNormalizes()
    {
        Assert.NotNull(PasscodeCodec.Normalize(PasscodeCodec.Generate()));
    }

    [Theory]
    [InlineData("K7QM-2XPD-9RTA-4WNC")]
    [InlineData("k7qm-2xpd-9rta-4wnc")]
    [InlineData("K7QM2XPD9RTA4WNC")]
    [InlineData("  K7QM 2XPD 9RTA 4WNC  ")]
    [InlineData("k7qm2xpd-9rta4wnc")]
    public void Typing_IsForgiving_AboutCaseSpacesAndDashes(string typed)
    {
        Assert.Equal("K7QM2XPD9RTA4WNC", PasscodeCodec.Normalize(typed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("K7QM-2XPD-9RTA")]           // too short
    [InlineData("K7QM-2XPD-9RTA-4WNC-ABCD")] // too long
    [InlineData("K7QM-2XPD-9RTA-4WN0")]      // 0 is not in the alphabet
    [InlineData("K7QM-2XPD-9RTA-4WNO")]      // neither is O
    [InlineData("K7QM-2XPD-9RTA-4WN!")]
    [InlineData("K7QM-2XPD-9RTA-4WNÇ")]
    public void ThingsThatCannotBePasscodes_NormalizeToNull(string? input)
    {
        Assert.Null(PasscodeCodec.Normalize(input));
    }

    [Fact]
    public void AHugeInput_IsRejectedWithoutBeingProcessedInFull()
    {
        Assert.Null(PasscodeCodec.Normalize(new string('A', 1_000_000)));
    }

    [Fact]
    public void Hashes_AreStableLowercaseHexOfTheRightLength_AndDifferPerCode()
    {
        var a = PasscodeCodec.Hash("K7QM2XPD9RTA4WNC");
        var b = PasscodeCodec.Hash("K7QM2XPD9RTA4WND");

        Assert.Equal(64, a.Length);
        Assert.Matches("^[0-9a-f]{64}$", a);
        Assert.Equal(a, PasscodeCodec.Hash("K7QM2XPD9RTA4WNC"));
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void TheHash_IsWhatAnyTypingStyleOfTheSameCodeProduces()
    {
        var code = PasscodeCodec.Generate();
        var typedSloppily = code.ToLowerInvariant().Replace("-", " ");

        Assert.Equal(
            PasscodeCodec.Hash(PasscodeCodec.Normalize(code)!),
            PasscodeCodec.Hash(PasscodeCodec.Normalize(typedSloppily)!));
    }
}

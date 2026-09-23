using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Auth;

public class OAuthStateProtectorTests
{
    private const string Secret = "a-signing-secret-that-is-long-enough-for-tests";

    private readonly MutableClock _clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));

    private OAuthStateProtector Create(string secret = Secret) =>
        new(Options.Create(new AuthOptions { Jwt = { Secret = secret } }), _clock);

    private static readonly OAuthAttempt Attempt = new("the-state", "the-verifier");

    [Fact]
    public void AnAttempt_SurvivesARoundTrip()
    {
        var protector = Create();

        Assert.Equal(Attempt, protector.Unprotect(protector.Protect(Attempt)));
    }

    [Fact]
    public void TheProtectedValue_DoesNotRevealTheVerifierInPlainText_ButIsNotEncryptedEither()
    {
        // Signed, not secret: it only ever lives in an httpOnly cookie on the user's own browser.
        var value = Create().Protect(Attempt);

        Assert.Equal(2, value.Split('.').Length);
        Assert.DoesNotContain("the-verifier", value);
    }

    [Fact]
    public void ChangingAnyPartOfTheValue_InvalidatesIt()
    {
        var protector = Create();
        var parts = protector.Protect(Attempt).Split('.');

        var flippedPayload = $"{Flip(parts[0])}.{parts[1]}";
        var flippedMac = $"{parts[0]}.{Flip(parts[1])}";

        Assert.Null(protector.Unprotect(flippedPayload));
        Assert.Null(protector.Unprotect(flippedMac));
    }

    [Fact]
    public void ASwappedPayload_WithAValidMacFromAnotherAttempt_IsRejected()
    {
        var protector = Create();
        var mine = protector.Protect(new OAuthAttempt("state-a", "verifier-a")).Split('.');
        var theirs = protector.Protect(new OAuthAttempt("state-b", "verifier-b")).Split('.');

        Assert.Null(protector.Unprotect($"{theirs[0]}.{mine[1]}"));
    }

    [Fact]
    public void AValueSignedWithAnotherKey_IsRejected()
    {
        var value = Create("another-secret-that-is-also-long-enough-to-use").Protect(Attempt);

        Assert.Null(Create().Unprotect(value));
    }

    [Fact]
    public void AnAttempt_IsValidForTenMinutesAndNoLonger()
    {
        var protector = Create();
        var value = protector.Protect(Attempt);

        _clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.NotNull(protector.Unprotect(value));

        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(protector.Unprotect(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nodot")]
    [InlineData("a.b.c")]
    [InlineData("!!!.???")]
    [InlineData("....")]
    [InlineData("e30.e30")]
    public void Garbage_IsRejectedWithoutThrowing(string? value)
    {
        Assert.Null(Create().Unprotect(value));
    }

    [Fact]
    public void Tokens_AreRandomAndLongEnough()
    {
        var tokens = Enumerable.Range(0, 200).Select(_ => OAuthStateProtector.NewToken()).ToList();

        Assert.Equal(200, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.True(t.Length >= 43)); // 256 bits, base64url
        Assert.All(tokens, t => Assert.Matches("^[A-Za-z0-9_-]+$", t));
    }

    [Fact]
    public void TheChallenge_MatchesTheOfficialPkceTestVector()
    {
        // RFC 7636, appendix B.
        Assert.Equal(
            "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            OAuthStateProtector.ChallengeFor("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    /// <summary>Changes one character while keeping the value the same length and alphabet.</summary>
    private static string Flip(string value) => (value[0] == 'A' ? 'B' : 'A') + value[1..];
}

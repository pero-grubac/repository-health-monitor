using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Controllers.Auth;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Auth;

/// <summary>The admin GitHub sign-in end to end, with a fake GitHub.</summary>
public class GitHubLoginFlowTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;
    private FakeGitHubOAuthClient GitHub => _factory.OAuth;
    private OAuthStateProtector Protector => _factory.Services.GetRequiredService<OAuthStateProtector>();

    public GitHubLoginFlowTests()
    {
        // Redirects must be looked at, not followed: that is where the security decisions are visible.
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private sealed record LoginStart(string State, string ChallengeInUrl, string CookieValue, Uri Location, HttpResponseMessage Response);

    private async Task<LoginStart> StartLogin()
    {
        var response = await _client.GetAsync("/api/auth/github/login");
        var location = response.Headers.Location!;
        var query = QueryHelpers.ParseQuery(location.Query);
        return new LoginStart(query["state"]!, query["code_challenge"]!, CookieValue(response, OAuthCookie.Name)!, location, response);
    }

    private Task<HttpResponseMessage> Callback(string query, string? oauthCookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/auth/github/callback?{query}");
        if (oauthCookie is not null) request.Headers.Add("Cookie", $"{OAuthCookie.Name}={oauthCookie}");
        return _client.SendAsync(request);
    }

    /// <summary>A whole successful trip: start the login, come back from GitHub with the right state.</summary>
    private async Task<(HttpResponseMessage Response, LoginStart Start)> CompleteLogin(string code = "the-code")
    {
        var start = await StartLogin();
        return (await Callback($"code={code}&state={Uri.EscapeDataString(start.State)}", start.CookieValue), start);
    }

    private static string? CookieValue(HttpResponseMessage response, string name)
    {
        var cookie = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith($"{name}="))
            : null;
        return cookie?[(name.Length + 1)..].Split(';')[0];
    }

    private static string? SetCookieLine(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values.FirstOrDefault(v => v.StartsWith($"{name}=")) : null;

    private async Task<HttpResponseMessage> WithSession(string url, string session)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", $"rh_session={session}");
        return await _client.SendAsync(request);
    }

    private static void AssertFailedLogin(HttpResponseMessage response, string expectedError)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/admin/login?error={expectedError}", response.Headers.Location!.OriginalString);
        Assert.Null(SetCookieLine(response, "rh_session"));   // no session, ever, on a failure
    }

    // ---- step 1: leaving for GitHub ----------------------------------------------------------------

    [Fact]
    public async Task Login_SendsTheBrowserToGitHubWithStateAndPkce()
    {
        var start = await StartLogin();
        var query = QueryHelpers.ParseQuery(start.Location.Query);

        Assert.Equal(HttpStatusCode.Redirect, start.Response.StatusCode);
        Assert.Equal("github.com", start.Location.Host);
        Assert.Equal("/login/oauth/authorize", start.Location.AbsolutePath);
        Assert.Equal("test-client-id", query["client_id"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.True(start.State.Length >= 43);
        Assert.Equal("false", query["allow_signup"]);
    }

    [Fact]
    public async Task Login_AsksForNoScopesAndNoRedirectUri_AndNeverPutsTheSecretInTheUrl()
    {
        var start = await StartLogin();
        var query = QueryHelpers.ParseQuery(start.Location.Query);

        Assert.False(query.ContainsKey("scope"));
        Assert.False(query.ContainsKey("redirect_uri"));
        Assert.DoesNotContain("test-client-secret", start.Location.ToString());
        Assert.DoesNotContain("client_secret", start.Location.ToString());
    }

    [Fact]
    public async Task Login_KeepsTheAttemptInAShortLivedLaxHttpOnlyCookieLimitedToTheOAuthPaths()
    {
        var start = await StartLogin();
        var cookie = SetCookieLine(start.Response, OAuthCookie.Name)!.ToLowerInvariant();

        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=lax", cookie);   // Strict would not survive the trip back from github.com
        Assert.Contains("path=/api/auth/github", cookie);
        Assert.Contains("max-age=600", cookie);
        Assert.True(start.Response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Login_TheChallengeInTheUrlMatchesTheVerifierOnlyTheCookieKnows()
    {
        var start = await StartLogin();

        var attempt = Protector.Unprotect(start.CookieValue)!;

        Assert.Equal(start.State, attempt.State);
        Assert.Equal(start.ChallengeInUrl, OAuthStateProtector.ChallengeFor(attempt.Verifier));
        Assert.NotEqual(attempt.State, attempt.Verifier);
        Assert.DoesNotContain(attempt.Verifier, start.Location.ToString()); // the verifier itself never leaves the server side
    }

    [Fact]
    public async Task Login_EveryAttemptGetsFreshSecrets()
    {
        var first = await StartLogin();
        var second = await StartLogin();

        Assert.NotEqual(first.State, second.State);
        Assert.NotEqual(first.ChallengeInUrl, second.ChallengeInUrl);
    }

    [Fact]
    public async Task Login_WhenNotConfigured_ExplainsInsteadOfRedirectingToGitHub()
    {
        using var unconfigured = _factory.WithWebHostBuilder(b => b.UseSetting("Auth:GitHub:ClientId", ""));
        var client = unconfigured.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/auth/github/login");

        Assert.Equal("/admin/login?error=unavailable", response.Headers.Location!.OriginalString);
        Assert.Null(SetCookieLine(response, OAuthCookie.Name));
    }

    // ---- step 2: coming back -----------------------------------------------------------------------

    [Fact]
    public async Task Callback_ForTheAdmin_CreatesASessionAndLandsOnTheAdminArea()
    {
        var (response, start) = await CompleteLogin("the-code");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/admin", response.Headers.Location!.OriginalString);

        var session = SetCookieLine(response, "rh_session")!.ToLowerInvariant();
        Assert.Contains("httponly", session);
        Assert.Contains("secure", session);
        Assert.Contains("samesite=strict", session);

        // GitHub was asked the right things, using the secret verifier from the cookie.
        var exchange = Assert.Single(GitHub.Exchanges);
        Assert.Equal("the-code", exchange.Code);
        Assert.Equal(Protector.Unprotect(start.CookieValue)!.Verifier, exchange.Verifier);
        Assert.Equal([FakeGitHubOAuthClient.AccessToken], GitHub.UserLookups);
    }

    [Fact]
    public async Task Callback_TheSessionItCreatesIsAnAdminSession()
    {
        var (response, _) = await CompleteLogin();
        var session = CookieValue(response, "rh_session")!;

        Assert.Equal(HttpStatusCode.OK, (await WithSession("/test/admin", session)).StatusCode);
        var me = await (await WithSession("/api/auth/me", session)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal("pero-grubac", me.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Callback_UsesTheCurrentLoginName_SoARenamedAdminStillGetsIn()
    {
        GitHub.User = new GitHubUser(ApiFactory.AdminGitHubId, "renamed-admin");

        var (response, _) = await CompleteLogin();

        var me = await (await WithSession("/api/auth/me", CookieValue(response, "rh_session")!)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("renamed-admin", me.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Callback_RefusesAnotherAccount_EvenOneWithTheAdminsUsername()
    {
        // Someone who registers "pero-grubac" after the real one renames or deletes theirs gets a different id.
        GitHub.User = new GitHubUser(ApiFactory.AdminGitHubId + 1, "pero-grubac");

        var (response, _) = await CompleteLogin();

        AssertFailedLogin(response, "forbidden");
    }

    [Fact]
    public async Task Callback_TheOneTimeAttemptIsSpent_EvenWhenTheLoginIsRefused()
    {
        GitHub.User = new GitHubUser(1, "someone-else");

        var (response, _) = await CompleteLogin();

        var cleared = SetCookieLine(response, OAuthCookie.Name)!;
        Assert.StartsWith($"{OAuthCookie.Name}=;", cleared);
        Assert.Contains("1970", cleared);
    }

    [Fact]
    public async Task Callback_WithTheWrongState_IsRejectedBeforeGitHubIsAsked()
    {
        var start = await StartLogin();

        var response = await Callback("code=the-code&state=forged-state-value", start.CookieValue);

        AssertFailedLogin(response, "expired");
        Assert.Empty(GitHub.Exchanges);
    }

    [Theory]
    [InlineData("")]
    [InlineData("&state=")]
    [InlineData("&state=" + "x")]
    public async Task Callback_WithAMissingOrEmptyState_IsRejected(string stateParam)
    {
        var start = await StartLogin();

        var response = await Callback($"code=the-code{stateParam}", start.CookieValue);

        AssertFailedLogin(response, "expired");
        Assert.Empty(GitHub.Exchanges);
    }

    [Fact]
    public async Task Callback_WithoutTheLoginCookie_IsRejected()
    {
        // The classic login CSRF: a link that finishes someone else's login in this browser.
        var start = await StartLogin();

        var response = await Callback($"code=the-code&state={Uri.EscapeDataString(start.State)}", oauthCookie: null);

        AssertFailedLogin(response, "expired");
        Assert.Empty(GitHub.Exchanges);
    }

    [Fact]
    public async Task Callback_WithATamperedCookie_IsRejected()
    {
        var start = await StartLogin();
        var parts = start.CookieValue.Split('.');
        var tampered = $"{parts[0]}.{(parts[1][0] == 'A' ? 'B' : 'A')}{parts[1][1..]}";

        var response = await Callback($"code=c&state={Uri.EscapeDataString(start.State)}", tampered);

        AssertFailedLogin(response, "expired");
    }

    [Fact]
    public async Task Callback_AfterTenMinutes_TheAttemptHasExpired()
    {
        var start = await StartLogin();
        _factory.Clock.Advance(TimeSpan.FromMinutes(11));

        var response = await Callback($"code=c&state={Uri.EscapeDataString(start.State)}", start.CookieValue);

        AssertFailedLogin(response, "expired");
        Assert.Empty(GitHub.Exchanges);
    }

    [Fact]
    public async Task Callback_WhenTheUserPressesCancelOnGitHub_ExplainsWithoutCreatingASession()
    {
        var start = await StartLogin();

        var response = await Callback($"error=access_denied&state={Uri.EscapeDataString(start.State)}", start.CookieValue);

        AssertFailedLogin(response, "denied");
        Assert.Empty(GitHub.Exchanges);
    }

    [Fact]
    public async Task Callback_WithoutACode_Fails()
    {
        var start = await StartLogin();

        var response = await Callback($"state={Uri.EscapeDataString(start.State)}", start.CookieValue);

        AssertFailedLogin(response, "failed");
        Assert.Empty(GitHub.Exchanges);
    }

    [Fact]
    public async Task Callback_WhenGitHubRefusesTheCode_Fails()
    {
        GitHub.Token = null;

        var (response, _) = await CompleteLogin();

        AssertFailedLogin(response, "failed");
        Assert.Empty(GitHub.UserLookups);
    }

    [Fact]
    public async Task Callback_WhenGitHubCannotSayWhoItIs_Fails()
    {
        GitHub.User = null;

        var (response, _) = await CompleteLogin();

        AssertFailedLogin(response, "failed");
    }

    [Fact]
    public async Task Callback_WhenNotConfigured_CreatesNoSessionWhateverIsSent()
    {
        using var unconfigured = _factory.WithWebHostBuilder(b => b.UseSetting("Auth:GitHub:AllowedUserId", "0"));
        var client = unconfigured.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/auth/github/callback?code=c&state=s");

        Assert.Equal("/admin/login?error=unavailable", response.Headers.Location!.OriginalString);
        Assert.Null(SetCookieLine(response, "rh_session"));
    }

    // ---- things that must never happen -------------------------------------------------------------

    [Fact]
    public async Task TheGitHubAccessToken_NeverAppearsInAnyResponseOrInTheSession()
    {
        var (response, _) = await CompleteLogin();

        var everything = string.Join("\n",
            response.Headers.SelectMany(h => h.Value.Select(v => $"{h.Key}: {v}")).Append(await response.Content.ReadAsStringAsync()));
        Assert.DoesNotContain(FakeGitHubOAuthClient.AccessToken, everything);
        Assert.DoesNotContain("test-client-secret", everything);

        // The session token is signed, not encrypted, so check its readable payload too.
        var payload = System.Text.Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(CookieValue(response, "rh_session")!.Split('.')[1]));
        Assert.DoesNotContain(FakeGitHubOAuthClient.AccessToken, payload);
    }

    [Fact]
    public async Task EveryRedirect_StaysOnThisSite()
    {
        var start = await StartLogin();
        var responses = new[]
        {
            (await Callback("code=c&state=wrong", start.CookieValue)).Headers.Location,                     // bad state
            (await Callback("error=access_denied", start.CookieValue)).Headers.Location,                    // denied
            (await CompleteLogin()).Response.Headers.Location,                                              // success
            (await _client.GetAsync("/api/auth/github/callback?code=c&state=s&redirect=https://evil.example")).Headers.Location,
        };

        Assert.All(responses, location =>
        {
            Assert.NotNull(location);
            Assert.False(location.IsAbsoluteUri);
            Assert.StartsWith("/admin", location.OriginalString);
        });
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task TheCallback_OnlyAnswersToGet(string method)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/auth/github/callback?code=c&state=s");
        request.Headers.Add("X-Requested-With", "test");

        var response = await _client.SendAsync(request);

        // A method the route does not declare is refused before it gets anywhere: 405 (wrong method), or 401 now that a route
        // that matches nothing falls back to "you must sign in". Either way the callback logic never ran.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.Unauthorized });
        Assert.Empty(_factory.OAuth.Exchanges);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task TheSignInEndpoints_AreRateLimited()
    {
        for (var i = 0; i < 20; i++)
            await _client.GetAsync("/api/auth/github/login");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await _client.GetAsync("/api/auth/github/login")).StatusCode);
    }

    [Fact]
    public void TheFailureCodes_AreTheOnesTheWebAppKnows()
    {
        // The sign-in page maps these to messages. Renaming one here would silently show no message there.
        Assert.Equal(["denied", "expired", "failed", "forbidden", "unavailable"],
            typeof(GitHubLoginController.Errors).GetFields().Select(f => (string)f.GetValue(null)!).Order());
    }
}

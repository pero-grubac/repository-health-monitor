using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Auth;

/// <summary>The authentication and authorization pipeline, driven through real HTTP requests.</summary>
public class AuthPipelineTests : IDisposable
{
    private const string CookieName = "rh_session";

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;
    private TokenService Tokens => _factory.Services.GetRequiredService<TokenService>();

    public AuthPipelineTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private static HttpRequestMessage Req(HttpMethod method, string url, string? sessionToken = null, bool csrf = false)
    {
        var request = new HttpRequestMessage(method, url);
        if (sessionToken is not null) request.Headers.Add("Cookie", $"{CookieName}={sessionToken}");
        if (csrf) request.Headers.Add("X-Requested-With", "test");
        return request;
    }

    private Task<HttpResponseMessage> Get(string url, string? sessionToken = null) =>
        _client.SendAsync(Req(HttpMethod.Get, url, sessionToken));

    private async Task<Passcode> SeedPasscode(TimeSpan validFor = default)
    {
        var passcode = new Passcode
        {
            Label = "Anna",
            CodeHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = _factory.Clock.Now.Add(validFor == default ? TimeSpan.FromHours(3) : validFor),
        };
        await _factory.SeedAsync(async db => await db.Passcodes.AddAsync(passcode));
        return passcode;
    }

    private async Task<string> FriendToken()
    {
        var passcode = await SeedPasscode();
        return Tokens.IssueFriend(passcode.Id, passcode.Label, passcode.ExpiresAt).Token;
    }

    private string AdminToken() => Tokens.IssueAdmin(ApiFactory.AdminGitHubId, "pero-grubac").Token;

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }

    // ---- who can reach what ------------------------------------------------------------------------

    [Fact]
    public async Task Guests_CanReachPublicEndpoints_ButNotFriendOrAdminOnes()
    {
        Assert.Equal(HttpStatusCode.OK, (await Get("/test/public")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/test/friend")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/test/admin")).StatusCode);
    }

    [Fact]
    public async Task Friends_CanReachFriendEndpoints_ButAreForbiddenFromAdminOnes()
    {
        var token = await FriendToken();

        var friend = await Get("/test/friend", token);
        var admin = await Get("/test/admin", token);

        Assert.Equal(HttpStatusCode.OK, friend.StatusCode);
        Assert.Equal("Anna", await friend.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
    }

    [Fact]
    public async Task Admins_CanReachEverything()
    {
        var token = AdminToken();

        Assert.Equal(HttpStatusCode.OK, (await Get("/test/friend", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get("/test/admin", token)).StatusCode);
    }

    [Theory]
    [InlineData("/test/friend", HttpStatusCode.Unauthorized)]
    [InlineData("/test/admin", HttpStatusCode.Unauthorized)]
    public async Task RejectedRequests_ComeBackAsProblemDetailsNotHtml(string url, HttpStatusCode expected)
    {
        var response = await Get(url);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task ForbiddenResponses_AreProblemDetailsToo()
    {
        var response = await Get("/test/admin", await FriendToken());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    // ---- forged and stolen tokens ------------------------------------------------------------------

    [Fact]
    public async Task ATokenSignedWithAnotherKey_IsRejected()
    {
        var attacker = new TokenService(
            Options.Create(new AuthOptions { Jwt = { Secret = "an-attackers-own-secret-that-is-long-enough" } }), TimeProvider.System);

        var response = await Get("/test/admin", attacker.IssueAdmin(ApiFactory.AdminGitHubId, "attacker").Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("evil-issuer", "repohealth-web")]
    [InlineData("repohealth-api", "some-other-audience")]
    public async Task ATokenForTheWrongIssuerOrAudience_IsRejectedEvenWithTheRightKey(string issuer, string audience)
    {
        var other = new TokenService(
            Options.Create(new AuthOptions { Jwt = { Secret = ApiFactory.TestSecret, Issuer = issuer, Audience = audience } }),
            TimeProvider.System);

        var response = await Get("/test/admin", other.IssueAdmin(ApiFactory.AdminGitHubId, "x").Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AnUnsignedAlgNoneToken_IsRejected()
    {
        var exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var forged = $"{Base64Url("""{"alg":"none","typ":"JWT"}""")}." +
                     $"{Base64Url($$"""{"sub":"1","name":"root","role":"admin","iss":"repohealth-api","aud":"repohealth-web","exp":{{exp}}}""")}.";

        var response = await Get("/test/admin", forged);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ChangingTheRoleInsideAValidTokenBreaksTheSignature()
    {
        var parts = (await FriendToken()).Split('.');
        var payload = FromBase64Url(parts[1]).Replace("\"friend\"", "\"admin\"");
        Assert.Contains("\"admin\"", payload);
        var tampered = $"{parts[0]}.{Base64Url(payload)}.{parts[2]}";

        var response = await Get("/test/admin", tampered);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("a.b.c")]
    [InlineData("")]
    public async Task AGarbageCookie_IsJustAnUnauthenticatedRequest_NotAnError(string cookie)
    {
        var response = await Get("/test/friend", cookie);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AValidTokenInTheAuthorizationHeader_IsIgnored()
    {
        var request = Req(HttpMethod.Get, "/test/admin");
        request.Headers.Add("Authorization", $"Bearer {AdminToken()}");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AValidTokenInTheQueryString_IsIgnored()
    {
        var response = await Get($"/test/admin?access_token={AdminToken()}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- expiry and revocation ---------------------------------------------------------------------

    [Fact]
    public async Task AdminSessions_ExpireAfterTheConfiguredHours()
    {
        var token = AdminToken();
        Assert.Equal(HttpStatusCode.OK, (await Get("/test/admin", token)).StatusCode);

        // The default is 8 hours: long enough for a working day, short enough that a copied cookie does not linger.
        _factory.Clock.Advance(TimeSpan.FromHours(7));
        Assert.Equal(HttpStatusCode.OK, (await Get("/test/admin", token)).StatusCode);

        _factory.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/test/admin", token)).StatusCode);
    }

    [Fact]
    public async Task FriendSessions_LastExactlyAsLongAsTheirPasscode()
    {
        var passcode = await SeedPasscode(TimeSpan.FromHours(2));
        var issued = Tokens.IssueFriend(passcode.Id, "Anna", passcode.ExpiresAt);

        Assert.Equal(passcode.ExpiresAt.ToUnixTimeSeconds(), issued.ExpiresAt.ToUnixTimeSeconds());

        _factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(HttpStatusCode.OK, (await Get("/test/friend", issued.Token)).StatusCode);

        _factory.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/test/friend", issued.Token)).StatusCode);
    }

    [Fact]
    public async Task RevokingAPasscode_KillsSessionsThatAreAlreadyOpen()
    {
        var passcode = await SeedPasscode();
        var token = Tokens.IssueFriend(passcode.Id, passcode.Label, passcode.ExpiresAt).Token;
        Assert.Equal(HttpStatusCode.OK, (await Get("/test/friend", token)).StatusCode);

        await _factory.SeedAsync(async db =>
        {
            var stored = await db.Passcodes.FindAsync(passcode.Id);
            stored!.RevokedAt = _factory.Clock.Now;
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/test/friend", token)).StatusCode);
    }

    [Fact]
    public async Task AFriendTokenForAPasscodeThatDoesNotExist_IsRejected()
    {
        var token = Tokens.IssueFriend(passcodeId: 9999, "Ghost", _factory.Clock.Now.AddHours(1)).Token;

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/test/friend", token)).StatusCode);
    }

    [Fact]
    public async Task RevokingAFriendsPasscode_NeverAffectsTheAdmin()
    {
        var passcode = await SeedPasscode();
        await _factory.SeedAsync(async db => (await db.Passcodes.FindAsync(passcode.Id))!.RevokedAt = _factory.Clock.Now);

        Assert.Equal(HttpStatusCode.OK, (await Get("/test/admin", AdminToken())).StatusCode);
    }

    // ---- /api/auth/me and logout -------------------------------------------------------------------

    [Fact]
    public async Task Me_ReportsGuestWithoutASession()
    {
        var me = await (await Get("/api/auth/me")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("guest", me.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, me.GetProperty("name").ValueKind);
    }

    [Fact]
    public async Task Me_ReportsTheRoleNameAndExpiryOfASession()
    {
        var friend = await (await Get("/api/auth/me", await FriendToken())).Content.ReadFromJsonAsync<JsonElement>();
        var admin = await (await Get("/api/auth/me", AdminToken())).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("friend", friend.GetProperty("role").GetString());
        Assert.Equal("Anna", friend.GetProperty("name").GetString());
        Assert.Equal("admin", admin.GetProperty("role").GetString());
        Assert.Equal("pero-grubac", admin.GetProperty("name").GetString());
        Assert.NotEqual(JsonValueKind.Null, admin.GetProperty("expiresAt").ValueKind);
    }

    [Fact]
    public async Task Me_TreatsAnExpiredOrRevokedSessionAsGuest_NotAsAnError()
    {
        var token = AdminToken();
        _factory.Clock.Advance(TimeSpan.FromDays(2));

        var response = await Get("/api/auth/me", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("guest", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());
    }

    [Fact]
    public async Task Me_IsNeverCached()
    {
        var response = await Get("/api/auth/me");

        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Logout_ClearsTheCookie()
    {
        var response = await _client.SendAsync(Req(HttpMethod.Post, "/api/auth/logout", AdminToken(), csrf: true));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"{CookieName}=;", setCookie);
        Assert.Contains("expires=Thu, 01 Jan 1970", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    // ---- the cookie itself -------------------------------------------------------------------------

    [Fact]
    public async Task TheSessionCookie_IsHttpOnlySecureAndSameSiteStrict()
    {
        var response = await _client.SendAsync(Req(HttpMethod.Post, "/test/session/admin"));

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.StartsWith($"{CookieName}=", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/", cookie);
        Assert.DoesNotContain("domain=", cookie);
        Assert.Contains("expires=", cookie);
    }

    // ---- CSRF --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task StateChangingApiRequests_WithoutTheCsrfHeader_AreRefused(string method)
    {
        var response = await _client.SendAsync(Req(new HttpMethod(method), "/api/auth/logout", AdminToken()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SafeRequests_NeedNoCsrfHeader()
    {
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/public/repos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task ABlankCsrfHeader_DoesNotCount()
    {
        var request = Req(HttpMethod.Post, "/api/auth/logout");
        request.Headers.Add("X-Requested-With", "  ");

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(request)).StatusCode);
    }

    // ---- errors ------------------------------------------------------------------------------------

    [Fact]
    public async Task UnhandledExceptions_BecomeProblemDetailsWithoutLeakingInternals()
    {
        var response = await Get("/test/boom");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("boom-secret-message", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain(" at RepoHealthMonitor", body);
    }
}

/// <summary>The signing key is the one secret the whole scheme rests on, so a bad one must stop the app from starting.</summary>
public class AuthStartupTests
{
    [Theory]
    [InlineData("")]
    [InlineData("too-short")]
    public void AMissingOrShortSigningSecret_RefusesToStart(string secret)
    {
        using var factory = new ApiFactory(secret);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Auth:Jwt:Secret", error.ToString());
    }
}

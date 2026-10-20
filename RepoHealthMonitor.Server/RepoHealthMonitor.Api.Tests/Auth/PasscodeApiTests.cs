using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Auth;

/// <summary>Friend passcodes end to end: admin creates and revokes, a friend redeems and gets a session.</summary>
public class PasscodeApiTests : IDisposable
{
    private const string CookieName = "rh_session";

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;
    private readonly string _adminToken;

    public PasscodeApiTests()
    {
        _client = _factory.CreateClient();
        _adminToken = _factory.Services.GetRequiredService<TokenService>().IssueAdmin(ApiFactory.AdminGitHubId, "pero-grubac").Token;
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private static HttpRequestMessage Req(
        HttpMethod method, string url, string? session = null, object? json = null, bool csrf = true)
    {
        var request = new HttpRequestMessage(method, url);
        if (session is not null) request.Headers.Add("Cookie", $"{CookieName}={session}");
        if (csrf) request.Headers.Add("X-Requested-With", "test");
        if (json is not null) request.Content = JsonContent.Create(json);
        return request;
    }

    private record Created(int Id, string Label, string Code, DateTimeOffset ExpiresAt);

    private async Task<Created> CreatePasscode(string label = "Anna", int hours = 24)
    {
        var response = await _client.SendAsync(Req(HttpMethod.Post, "/api/admin/passcodes", _adminToken, new { label, hours }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Created>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
    }

    private Task<HttpResponseMessage> Redeem(string code, bool csrf = true) =>
        _client.SendAsync(Req(HttpMethod.Post, "/api/friend/session", json: new { code }, csrf: csrf));

    private static string? SessionFrom(HttpResponseMessage response)
    {
        var cookie = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith($"{CookieName}="))
            : null;
        return cookie?[(CookieName.Length + 1)..].Split(';')[0];
    }

    private async Task<JsonElement> AdminList()
    {
        var response = await _client.SendAsync(Req(HttpMethod.Get, "/api/admin/passcodes", _adminToken));
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> BodyWithoutTraceId(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>();
        body!.Remove("traceId");
        return JsonSerializer.Serialize(body);
    }

    // ---- admin: who may manage passcodes -----------------------------------------------------------

    [Fact]
    public async Task Guests_CannotManagePasscodes()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.SendAsync(Req(HttpMethod.Get, "/api/admin/passcodes"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.SendAsync(Req(HttpMethod.Post, "/api/admin/passcodes", json: new { label = "x", hours = 1 }))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.SendAsync(Req(HttpMethod.Delete, "/api/admin/passcodes/1"))).StatusCode);
    }

    [Fact]
    public async Task Friends_CannotManagePasscodes_EvenTheirOwn()
    {
        var created = await CreatePasscode();
        var friend = SessionFrom(await Redeem(created.Code))!;

        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(Req(HttpMethod.Get, "/api/admin/passcodes", friend))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", friend))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(Req(HttpMethod.Post, "/api/admin/passcodes", friend, new { label = "x", hours = 1 }))).StatusCode);
    }

    [Fact]
    public async Task ChangingPasscodesNeedsTheCsrfHeader()
    {
        var created = await CreatePasscode();

        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(Req(HttpMethod.Post, "/api/admin/passcodes", _adminToken, new { label = "x", hours = 1 }, csrf: false))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", _adminToken, csrf: false))).StatusCode);
    }

    // ---- admin: creating ---------------------------------------------------------------------------

    [Fact]
    public async Task Creating_ReturnsTheCodeOnceInTheFriendlyFormat()
    {
        var response = await _client.SendAsync(
            Req(HttpMethod.Post, "/api/admin/passcodes", _adminToken, new { label = "  Anna (recruiter)  ", hours = 48 }));
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Matches(new Regex("^[A-HJKMNP-Z2-9]{4}(-[A-HJKMNP-Z2-9]{4}){3}$"), json.GetProperty("code").GetString()!);
        Assert.Equal("Anna (recruiter)", json.GetProperty("label").GetString());
        Assert.Equal(_factory.Clock.Now.AddHours(48).ToUnixTimeSeconds(), json.GetProperty("expiresAt").GetDateTimeOffset().ToUnixTimeSeconds());
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal($"/api/admin/passcodes/{json.GetProperty("id").GetInt32()}", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task ThePlaintextCode_IsNeverStored()
    {
        var created = await CreatePasscode();

        var stored = await _factory.Services.CreateScope().ServiceProvider
            .GetRequiredService<RepoHealthMonitor.Api.Data.AppDbContext>().Passcodes.SingleAsync();

        Assert.NotEqual(created.Code, stored.CodeHash);
        Assert.DoesNotContain(created.Code.Replace("-", ""), stored.CodeHash, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(PasscodeCodec.Hash(PasscodeCodec.Normalize(created.Code)!), stored.CodeHash);
    }

    [Fact]
    public async Task EveryPasscode_GetsItsOwnCode()
    {
        var first = await CreatePasscode("A");
        var second = await CreatePasscode("B");

        Assert.NotEqual(first.Code, second.Code);
    }

    [Theory]
    [InlineData("", 24)]
    [InlineData("   ", 24)]
    [InlineData("Anna", 0)]
    [InlineData("Anna", -5)]
    [InlineData("Anna", 721)]
    public async Task Creating_WithBadInput_IsRejectedWithProblemDetails(string label, int hours)
    {
        var response = await _client.SendAsync(Req(HttpMethod.Post, "/api/admin/passcodes", _adminToken, new { label, hours }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Creating_WithATooLongLabel_IsRejected()
    {
        var response = await _client.SendAsync(
            Req(HttpMethod.Post, "/api/admin/passcodes", _adminToken, new { label = new string('x', 61), hours = 1 }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Creating_ForTheMaximumThirtyDays_IsAccepted()
    {
        await CreatePasscode(hours: 720);
    }

    // ---- admin: listing ----------------------------------------------------------------------------

    [Fact]
    public async Task Listing_ShowsStatusAndUsage_ButNeverTheCodeOrItsHash()
    {
        var created = await CreatePasscode("Anna");

        var raw = await (await _client.SendAsync(Req(HttpMethod.Get, "/api/admin/passcodes", _adminToken))).Content.ReadAsStringAsync();
        var item = JsonDocument.Parse(raw).RootElement[0];

        Assert.Equal("Anna", item.GetProperty("label").GetString());
        Assert.Equal("Active", item.GetProperty("status").GetString());
        Assert.Equal(0, item.GetProperty("redeemCount").GetInt32());
        Assert.DoesNotContain(created.Code, raw);
        Assert.DoesNotContain(created.Code.Replace("-", ""), raw);
        Assert.DoesNotContain("hash", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"code\"", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Listing_PutsTheNewestFirst_AndReportsExpiredAndRevoked()
    {
        var old = await CreatePasscode("old", hours: 1);
        _factory.Clock.Advance(TimeSpan.FromMinutes(5));
        var revoked = await CreatePasscode("revoked", hours: 24);
        await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{revoked.Id}", _adminToken));
        _factory.Clock.Advance(TimeSpan.FromHours(2)); // the first one has now expired
        await CreatePasscode("fresh", hours: 24);

        var list = await AdminList();
        var byLabel = list.EnumerateArray().ToDictionary(p => p.GetProperty("label").GetString()!, p => p.GetProperty("status").GetString());

        Assert.Equal("fresh", list[0].GetProperty("label").GetString());
        Assert.Equal("Expired", byLabel["old"]);
        Assert.Equal("Revoked", byLabel["revoked"]);
        Assert.Equal("Active", byLabel["fresh"]);
        Assert.Equal(3, list.GetArrayLength());
        _ = old;
    }

    // ---- admin: revoking ---------------------------------------------------------------------------

    [Fact]
    public async Task Revoking_MarksItRevoked_AndAnUnknownIdIsNotFound()
    {
        var created = await CreatePasscode();

        var revoke = await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", _adminToken));
        var unknown = await _client.SendAsync(Req(HttpMethod.Delete, "/api/admin/passcodes/9999", _adminToken));

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("Revoked", (await AdminList())[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Revoking_Twice_IsHarmlessAndKeepsTheFirstTimestamp()
    {
        var created = await CreatePasscode();
        await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", _adminToken));
        var firstRevokedAt = _factory.Clock.Now;
        _factory.Clock.Advance(TimeSpan.FromHours(1));

        var again = await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", _adminToken));

        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        var stored = await _factory.Services.CreateScope().ServiceProvider
            .GetRequiredService<RepoHealthMonitor.Api.Data.AppDbContext>().Passcodes.SingleAsync();
        Assert.Equal(firstRevokedAt, stored.RevokedAt);
    }

    // ---- friend: redeeming -------------------------------------------------------------------------

    [Fact]
    public async Task Redeeming_GivesAFriendSession_ThatLastsAsLongAsThePasscode()
    {
        var created = await CreatePasscode("Anna", hours: 6);

        var response = await Redeem(created.Code);
        var session = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("friend", session.GetProperty("role").GetString());
        Assert.Equal("Anna", session.GetProperty("name").GetString());
        Assert.Equal(created.ExpiresAt.ToUnixTimeSeconds(), session.GetProperty("expiresAt").GetDateTimeOffset().ToUnixTimeSeconds());

        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("httponly", setCookie);
        Assert.Contains("samesite=strict", setCookie);
        Assert.Contains("secure", setCookie);
        // The code itself must never come back to the browser.
        Assert.DoesNotContain(created.Code.Replace("-", ""), (await response.Content.ReadAsStringAsync()).ToUpperInvariant());
    }

    [Fact]
    public async Task TheSessionFromRedeeming_WorksForFriendEndpoints_ButNotAdminOnes()
    {
        var token = SessionFrom(await Redeem((await CreatePasscode("Anna")).Code))!;

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Req(HttpMethod.Get, "/test/friend", token))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(Req(HttpMethod.Get, "/test/admin", token))).StatusCode);
        var me = await (await _client.SendAsync(Req(HttpMethod.Get, "/api/auth/me", token))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("friend", me.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Redeeming_IsRecordedForTheAdmin()
    {
        var created = await CreatePasscode();
        await Redeem(created.Code);
        _factory.Clock.Advance(TimeSpan.FromMinutes(10));
        await Redeem(created.Code);

        var item = (await AdminList())[0];

        Assert.Equal(2, item.GetProperty("redeemCount").GetInt32());
        Assert.Equal(_factory.Clock.Now.ToUnixTimeSeconds(), item.GetProperty("lastUsedAt").GetDateTimeOffset().ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("lower")]
    [InlineData("nodashes")]
    [InlineData("spaces")]
    public async Task Redeeming_ForgivesHowTheCodeWasTyped(string style)
    {
        var code = (await CreatePasscode()).Code;
        var typed = style switch
        {
            "lower" => code.ToLowerInvariant(),
            "nodashes" => code.Replace("-", ""),
            _ => $"  {code.Replace("-", " ")}  ",
        };

        Assert.Equal(HttpStatusCode.OK, (await Redeem(typed)).StatusCode);
    }

    [Fact]
    public async Task EveryKindOfFailure_LooksExactlyTheSame()
    {
        var expired = await CreatePasscode("expired", hours: 1);
        var revoked = await CreatePasscode("revoked", hours: 24);
        await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{revoked.Id}", _adminToken));
        _factory.Clock.Advance(TimeSpan.FromHours(2));

        var wrong = await Redeem(PasscodeCodec.Generate());
        var expiredResponse = await Redeem(expired.Code);
        var revokedResponse = await Redeem(revoked.Code);
        var malformed = await Redeem("not-a-passcode");

        Assert.All([wrong, expiredResponse, revokedResponse, malformed], r =>
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain(r.Headers, h => h.Key == "Set-Cookie");
        });
        var reference = await BodyWithoutTraceId(wrong);
        Assert.Equal(reference, await BodyWithoutTraceId(expiredResponse));
        Assert.Equal(reference, await BodyWithoutTraceId(revokedResponse));
        Assert.Equal(reference, await BodyWithoutTraceId(malformed));
    }

    [Fact]
    public async Task Redeeming_WithoutACode_IsABadRequest()
    {
        var empty = await _client.SendAsync(Req(HttpMethod.Post, "/api/friend/session", json: new { code = "" }));
        var missing = await _client.SendAsync(Req(HttpMethod.Post, "/api/friend/session", json: new { }));

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task Redeeming_NeedsTheCsrfHeader()
    {
        var created = await CreatePasscode();

        Assert.Equal(HttpStatusCode.Forbidden, (await Redeem(created.Code, csrf: false)).StatusCode);
    }

    [Fact]
    public async Task ARedeemFailure_DoesNotCountAsUse()
    {
        var created = await CreatePasscode();
        await Redeem(PasscodeCodec.Generate());

        Assert.Equal(0, (await AdminList())[0].GetProperty("redeemCount").GetInt32());
        _ = created;
    }

    // ---- revocation, end to end --------------------------------------------------------------------

    [Fact]
    public async Task RevokingAPasscode_CutsOffTheFriendWhoIsAlreadyLoggedIn()
    {
        var created = await CreatePasscode("Anna");
        var friend = SessionFrom(await Redeem(created.Code))!;
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Req(HttpMethod.Get, "/test/friend", friend))).StatusCode);

        await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", _adminToken));

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Req(HttpMethod.Get, "/test/friend", friend))).StatusCode);
        var me = await (await _client.SendAsync(Req(HttpMethod.Get, "/api/auth/me", friend))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("guest", me.GetProperty("role").GetString());
    }

    [Fact]
    public async Task ARevokedPasscode_CannotBeRedeemedAgain()
    {
        var created = await CreatePasscode();
        await _client.SendAsync(Req(HttpMethod.Delete, $"/api/admin/passcodes/{created.Id}", _adminToken));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Redeem(created.Code)).StatusCode);
    }

    [Fact]
    public async Task AnExpiredPasscode_CannotBeRedeemed()
    {
        var created = await CreatePasscode(hours: 1);
        Assert.Equal(HttpStatusCode.OK, (await Redeem(created.Code)).StatusCode);

        _factory.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Redeem(created.Code)).StatusCode);
    }

    [Fact]
    public async Task WhenThePasscodeExpires_TheFriendSessionEndsWithIt()
    {
        var created = await CreatePasscode(hours: 2);
        var friend = SessionFrom(await Redeem(created.Code))!;

        _factory.Clock.Advance(TimeSpan.FromHours(3));

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Req(HttpMethod.Get, "/test/friend", friend))).StatusCode);
    }
}

/// <summary>Guessing protection. Each test gets its own application, so limiter state never leaks between tests.</summary>
public class PasscodeRateLimitTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public PasscodeRateLimitTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private Task<HttpResponseMessage> Guess(string? code = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/friend/session")
        {
            Content = JsonContent.Create(new { code = code ?? PasscodeCodec.Generate() }),
        };
        request.Headers.Add("X-Requested-With", "test");
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task AfterFiveAttempts_FurtherOnesAreRefusedWithRetryAfter()
    {
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Guess()).StatusCode);

        var sixth = await Guess();

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal("application/problem+json", sixth.Content.Headers.ContentType?.MediaType);
        Assert.True(sixth.Headers.TryGetValues("Retry-After", out var retry));
        Assert.InRange(int.Parse(retry.Single()), 1, 60);
    }

    [Fact]
    public async Task ACorrectCodeIsRefusedToo_OnceTheLimitIsHit()
    {
        var admin = _factory.Services.GetRequiredService<TokenService>().IssueAdmin(ApiFactory.AdminGitHubId, "admin").Token;
        var create = new HttpRequestMessage(HttpMethod.Post, "/api/admin/passcodes")
        {
            Content = JsonContent.Create(new { label = "Anna", hours = 1 }),
        };
        create.Headers.Add("Cookie", $"rh_session={admin}");
        create.Headers.Add("X-Requested-With", "test");
        var code = (await (await _client.SendAsync(create)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        for (var i = 0; i < 5; i++) await Guess();

        // Otherwise an attacker could keep guessing and simply ignore the failures.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Guess(code)).StatusCode);
    }

    [Fact]
    public async Task TheLimit_DoesNotApplyToTheRestOfTheApi()
    {
        for (var i = 0; i < 6; i++) await Guess();

        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/public/repos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/auth/me")).StatusCode);
    }
}

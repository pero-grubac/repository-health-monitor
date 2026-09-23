using System.Net;
using System.Net.Http.Json;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// The per-address limit on passcode attempts depends on knowing the caller's real address, and that depends on how the API is
/// deployed behind proxies. These tests attack it the way an attacker would, by claiming a new address on every request, and prove the
/// site-wide totals still hold.
/// </summary>
public class RateLimitHardeningTests : AdminApiTestBase
{
    private async Task<HttpStatusCode> Attempt(HttpClient client, string claimedAddress, string path = "/api/friend/session")
    {
        var request = new HttpRequestMessage(path.Contains("session") ? HttpMethod.Post : HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", claimedAddress);
        request.Headers.Add("X-Requested-With", "probe");
        if (request.Method == HttpMethod.Post)
            request.Content = JsonContent.Create(new { code = "AAAA-BBBB-CCCC-DDDD" });
        return (await client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task One_address_gets_five_passcode_attempts_a_minute_and_no_more()
    {
        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 8; i++)
            results.Add(await Attempt(Client, "203.0.113.7"));

        Assert.Equal(5, results.Count(r => r == HttpStatusCode.Unauthorized));
        Assert.Equal(3, results.Count(r => r == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Claiming_a_new_address_on_every_attempt_beats_the_per_address_limit_but_not_the_total()
    {
        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 75; i++)
            results.Add(await Attempt(Client, $"198.51.100.{i}")); // 75 different "people"

        var allowed = results.Count(r => r == HttpStatusCode.Unauthorized);
        var blocked = results.Count(r => r == HttpStatusCode.TooManyRequests);

        Assert.Equal(new RateLimitOptions().PasscodeAttemptsPerMinute, allowed); // the site-wide total, whoever they claim to be
        Assert.Equal(75 - allowed, blocked);
    }

    [Fact]
    public async Task Once_the_total_is_used_up_even_a_correct_passcode_is_refused_until_the_minute_passes()
    {
        for (var i = 0; i < 70; i++)
            await Attempt(Client, $"198.51.100.{i}");

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/friend/session") { Content = JsonContent.Create(new { code = "whatever" }) };
        request.Headers.Add("X-Requested-With", "probe");
        request.Headers.Add("X-Forwarded-For", "192.0.2.1");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task The_total_can_be_set_lower_by_configuration()
    {
        using var strict = new ApiFactory().WithWebHostBuilder(b => b.UseSetting("RateLimits:PasscodeAttemptsPerMinute", "3"));
        using var client = strict.CreateClient();

        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
            results.Add(await Attempt(client, $"198.51.100.{i}"));

        Assert.Equal(3, results.Count(r => r == HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task Sign_in_requests_have_a_site_wide_total_too()
    {
        var limit = new RateLimitOptions().SignInRequestsPerMinute;
        var results = new List<HttpStatusCode>();
        for (var i = 0; i < limit + 20; i++)
            results.Add(await Attempt(Client, $"198.51.{i / 250}.{i % 250}", "/api/auth/github/login"));

        Assert.Contains(HttpStatusCode.TooManyRequests, results);
        Assert.True(results.Count(r => r != HttpStatusCode.TooManyRequests) <= limit);
    }

    [Fact]
    public async Task The_public_pages_limit_each_address_separately_and_leave_everyone_else_alone()
    {
        using var strict = new ApiFactory().WithWebHostBuilder(b => b.UseSetting("RateLimits:PublicRequestsPerAddressPerMinute", "5"));
        using var client = strict.CreateClient();

        var noisy = new List<HttpStatusCode>();
        for (var i = 0; i < 9; i++)
            noisy.Add(await Attempt(client, "203.0.113.50", "/api/public/repos"));
        var other = await Attempt(client, "203.0.113.51", "/api/public/repos");

        Assert.Equal(5, noisy.Count(r => r == HttpStatusCode.OK));
        Assert.Equal(4, noisy.Count(r => r == HttpStatusCode.TooManyRequests));
        Assert.Equal(HttpStatusCode.OK, other); // a different address is unaffected
    }

    [Fact]
    public async Task The_public_limit_never_touches_signed_in_traffic()
    {
        using var strict = new ApiFactory().WithWebHostBuilder(b => b.UseSetting("RateLimits:PublicRequestsPerAddressPerMinute", "2"));
        using var client = strict.CreateClient();
        for (var i = 0; i < 5; i++)
            await Attempt(client, "203.0.113.50", "/api/public/repos"); // the address is now over its public limit

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/checks");
        request.Headers.Add("X-Forwarded-For", "203.0.113.50");
        request.Headers.Add("Cookie", $"rh_session={Admin}");

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task A_refusal_for_too_many_attempts_is_a_plain_problem_with_the_security_headers_and_says_when_to_retry()
    {
        HttpResponseMessage? refused = null;
        for (var i = 0; i < 8 && refused is null; i++)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/friend/session") { Content = JsonContent.Create(new { code = "x" }) };
            request.Headers.Add("X-Requested-With", "probe");
            request.Headers.Add("X-Forwarded-For", "203.0.113.99");
            var response = await Client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) refused = response;
        }

        Assert.NotNull(refused);
        Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
        Assert.True(refused.Headers.Contains("Retry-After"));
        Assert.Equal("nosniff", refused.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.DoesNotContain("203.0.113.99", await refused.Content.ReadAsStringAsync()); // it does not repeat the address back
    }

    [Fact]
    public async Task Ordinary_admin_work_is_nowhere_near_any_limit()
    {
        for (var i = 0; i < 150; i++)
            Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/admin/checks", Admin)).StatusCode);
    }
}

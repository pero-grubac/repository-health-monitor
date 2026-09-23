using System.Net;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// The headers that tell a browser to be strict with what this API sends, and the absence of the ones that help an attacker.
/// They must be on every response, including errors, refusals and downloads, because those are the ones nobody looks at.
/// </summary>
public class ResponseHeaderTests : AdminApiTestBase
{
    public static TheoryData<string, string> Responses => new()
    {
        { "GET", "/health" },
        { "GET", "/api/public/repos" }, // a success
        { "GET", "/api/public/repos/999999" }, // a 404
        { "GET", "/api/auth/me" },
        { "GET", "/api/admin/repos" }, // a 401
        { "GET", "/api/admin/reports/export.csv" }, // a 401 where a download would be
        { "POST", "/api/auth/logout" }, // a 403: no CSRF header
        { "GET", "/api/does-not-exist" }, // no route at all
        { "GET", "/test/boom" }, // an unhandled exception
    };

    private async Task<HttpResponseMessage> Fetch(string method, string url) =>
        await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

    [Theory]
    [MemberData(nameof(Responses))]
    public async Task Every_response_tells_the_browser_not_to_sniff_frame_load_or_forward(string method, string url)
    {
        var response = await Fetch(method, url);

        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Equal("same-origin", Header(response, "Cross-Origin-Resource-Policy"));
        Assert.Equal("same-origin", Header(response, "Cross-Origin-Opener-Policy"));

        var csp = Header(response, "Content-Security-Policy")!;
        Assert.Contains("default-src 'none'", csp); // nothing may be loaded or run from an API response
        Assert.Contains("frame-ancestors 'none'", csp); // and it may not be framed by any site
        Assert.Contains("form-action 'none'", csp);
        Assert.Contains("base-uri 'none'", csp);

        var permissions = Header(response, "Permissions-Policy")!;
        Assert.Contains("camera=()", permissions);
        Assert.Contains("microphone=()", permissions);
        Assert.Contains("geolocation=()", permissions);
    }

    [Theory]
    [MemberData(nameof(Responses))]
    public async Task No_response_names_the_server_or_the_framework(string method, string url)
    {
        var response = await Fetch(method, url);

        foreach (var name in new[] { "Server", "X-Powered-By", "X-AspNet-Version", "X-AspNetMvc-Version", "X-SourceFiles" })
            Assert.False(response.Headers.NonValidated.Contains(name) || response.Content.Headers.NonValidated.Contains(name), $"{url} sent {name}");
    }

    [Fact]
    public async Task Strict_transport_security_is_sent_over_https_and_only_then()
    {
        var plain = await Fetch("GET", "/health");
        var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Forwarded-Proto", "https"); // what the proxy in front of the API adds when the visitor used https
        var secure = await Client.SendAsync(request);

        Assert.Null(Header(plain, "Strict-Transport-Security"));
        var hsts = Header(secure, "Strict-Transport-Security")!;
        Assert.Contains("max-age=63072000", hsts);
        Assert.Contains("includeSubDomains", hsts);
    }

    [Fact]
    public async Task A_download_carries_the_same_headers_and_a_filename_that_cannot_split_a_header()
    {
        var response = await Send(HttpMethod.Get, "/api/admin/reports/export.csv", Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        var disposition = string.Join(";", response.Content.Headers.GetValues("Content-Disposition"));
        Assert.DoesNotContain('\r', disposition);
        Assert.DoesNotContain('\n', disposition);
        Assert.Matches("^attachment;.*filename=repohealth-(week|month)-[0-9-]+\\.csv", disposition);
    }

    [Fact]
    public async Task Private_responses_are_never_cached_by_the_browser_or_a_shared_cache()
    {
        var admin = await Send(HttpMethod.Get, "/api/admin/repos", Admin);
        var friend = await Send(HttpMethod.Get, "/api/friend/repos", await Friend());

        foreach (var response in new[] { admin, friend })
        {
            var cache = response.Headers.CacheControl?.ToString() ?? "";
            Assert.Contains("no-store", cache);
            Assert.DoesNotContain("public", cache);
        }
    }

    // ---- CORS: no other site may read these responses ----------------------------------------------

    [Theory]
    [InlineData("/api/public/repos")]
    [InlineData("/api/auth/me")]
    [InlineData("/health")]
    public async Task A_request_from_another_site_is_never_granted_cross_origin_access(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Origin", "https://evil.example");

        var response = await Client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task A_logged_in_admins_data_is_not_readable_by_another_site()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/repos");
        request.Headers.Add("Cookie", $"rh_session={Admin}");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await Client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin")); // the browser will not hand the reply to the other site
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Theory]
    [InlineData("POST", "/api/admin/scans")]
    [InlineData("PUT", "/api/admin/rules")]
    [InlineData("DELETE", "/api/admin/passcodes/1")]
    [InlineData("POST", "/api/friend/session")]
    [InlineData("POST", "/api/auth/logout")]
    public async Task A_preflight_from_another_site_is_never_answered_with_permission(string method, string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, url);
        request.Headers.Add("Origin", "https://evil.example");
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", "x-requested-with, content-type");

        var response = await Client.SendAsync(request);

        // Without an "allowed" answer to the preflight, a browser refuses to send the real request with the custom header.
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Methods"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Headers"));
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.First()
        : response.Content.Headers.TryGetValues(name, out var content) ? content.First()
        : null;
}

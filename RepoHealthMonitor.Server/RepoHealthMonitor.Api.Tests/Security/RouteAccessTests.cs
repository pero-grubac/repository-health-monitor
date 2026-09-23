using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// A sweep of EVERY route the application has, not a hand-picked few. It answers "who can reach what" from the running app's
/// own route table, and it fails the moment someone adds a route without deciding who may use it.
/// </summary>
public partial class RouteAccessTests : AdminApiTestBase
{
    /// <summary>
    /// The only routes anyone can call without signing in. This list is the security decision: adding a route here is a
    /// deliberate act, and a new anonymous route that is not listed fails the tests below.
    /// </summary>
    private static readonly HashSet<string> Anonymous =
    [
        "GET /health",
        "GET /api/public/repos",
        "GET /api/public/repos/{id:int}",
        "POST /api/friend/session", // redeeming a passcode: how a friend gets a session in the first place
        "GET /api/auth/me", // "who am I": answers "guest" without a session
        "POST /api/auth/logout",
        "GET /api/auth/github/login",
        "GET /api/auth/github/callback",
    ];

    private sealed record Route(string Method, string Pattern, string? Policy, bool AllowsAnonymous)
    {
        public string Key => $"{Method} /{Pattern.TrimStart('/')}";

        /// <summary>A URL that reaches the route, with a plausible value for every parameter.</summary>
        public string Url => "/" + ParameterRegex().Replace(Pattern.TrimStart('/'), "1");
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex ParameterRegex();

    /// <summary>Every application route (the test-only ones are left out).</summary>
    private IReadOnlyList<Route> Routes()
    {
        var routes = new List<Route>();
        foreach (var endpoint in Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = endpoint.RoutePattern.RawText ?? "";
            if (pattern.StartsWith("test/", StringComparison.OrdinalIgnoreCase))
                continue;

            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
            var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            var policy = authorize.Select(a => a.Policy).FirstOrDefault(p => p is not null);
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;

            foreach (var method in methods)
                routes.Add(new Route(method, pattern, policy, anonymous));
        }
        return routes;
    }

    private static bool IsUnsafe(string method) => method is "POST" or "PUT" or "PATCH" or "DELETE";

    // ---- the route table itself --------------------------------------------------------------------

    [Fact]
    public void The_app_has_routes_to_check()
    {
        // Guards the sweep against silently checking nothing.
        Assert.True(Routes().Count > 30, $"only {Routes().Count} routes found");
    }

    [Fact]
    public void The_routes_open_to_everyone_are_exactly_the_ones_listed_no_more_and_no_fewer()
    {
        var open = Routes().Where(r => r.AllowsAnonymous).Select(r => r.Key).ToHashSet();

        Assert.Equal(Anonymous.Order().ToList(), open.Order().ToList());
    }

    [Fact]
    public void Every_other_route_names_a_policy_and_it_is_never_weaker_than_the_area_it_lives_in()
    {
        foreach (var route in Routes().Where(r => !Anonymous.Contains(r.Key)))
        {
            Assert.False(route.AllowsAnonymous, $"{route.Key} is open to everyone");
            Assert.True(route.Policy is Policies.Admin or Policies.Friend, $"{route.Key} has policy '{route.Policy}'");

            if (route.Pattern.StartsWith("api/admin", StringComparison.OrdinalIgnoreCase))
                Assert.True(route.Policy == Policies.Admin, $"{route.Key} is under /api/admin but its policy is {route.Policy}");
            if (route.Pattern.StartsWith("api/friend", StringComparison.OrdinalIgnoreCase))
                Assert.True(route.Policy == Policies.Friend, $"{route.Key} is under /api/friend but its policy is {route.Policy}");
        }
    }

    [Fact]
    public void Every_route_states_who_may_use_it_so_none_relies_on_the_safety_net()
    {
        var silent = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => !(e.RoutePattern.RawText ?? "").StartsWith("test/"))
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null && e.Metadata.GetOrderedMetadata<IAuthorizeData>().Count == 0)
            .Select(e => e.RoutePattern.RawText);

        Assert.Empty(silent);
    }

    [Fact]
    public async Task A_route_that_says_nothing_about_who_may_use_it_is_refused_to_everyone_who_is_not_signed_in()
    {
        // The test-only route /test/undecorated has no attribute at all: a new controller written in a hurry looks just like it.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/test/undecorated")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/test/undecorated", await Friend())).StatusCode);
    }

    [Fact]
    public void Nothing_outside_the_api_area_exists_except_the_health_check()
    {
        var outside = Routes().Where(r => !r.Pattern.StartsWith("api/", StringComparison.OrdinalIgnoreCase)).Select(r => r.Key);

        Assert.Equal(["GET /health"], outside.Distinct());
    }

    [Fact]
    public void There_are_no_development_or_debug_routes()
    {
        var suspicious = Routes().Where(r => Regex.IsMatch(r.Pattern, "dev|debug|swagger|openapi|trace|admin-?backdoor|seed|reset", RegexOptions.IgnoreCase)
                                             && !r.Pattern.StartsWith("api/admin", StringComparison.OrdinalIgnoreCase)).Select(r => r.Key);

        Assert.Empty(suspicious);
    }

    // ---- what actually happens when each route is called -------------------------------------------

    [Fact]
    public async Task Without_a_session_every_protected_route_answers_401_and_never_does_the_work()
    {
        var failures = new List<string>();
        foreach (var route in Routes().Where(r => !Anonymous.Contains(r.Key)))
        {
            // The CSRF header is sent so the request gets as far as authentication.
            var request = new HttpRequestMessage(new HttpMethod(route.Method), route.Url);
            if (IsUnsafe(route.Method)) request.Headers.Add("X-Requested-With", "probe");

            var response = await Client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                failures.Add($"{route.Key} -> {(int)response.StatusCode}");
        }

        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }

    [Fact]
    public async Task A_friend_session_can_reach_only_friend_routes_and_is_turned_away_from_every_admin_route()
    {
        var friend = await Friend();
        var failures = new List<string>();

        foreach (var route in Routes().Where(r => !Anonymous.Contains(r.Key)))
        {
            var response = await Send(new HttpMethod(route.Method), route.Url, friend, json: IsUnsafe(route.Method) ? new { } : null);
            var adminOnly = route.Policy == Policies.Admin;

            if (adminOnly && response.StatusCode != HttpStatusCode.Forbidden)
                failures.Add($"{route.Key} answered a friend with {(int)response.StatusCode}, not 403");
            if (!adminOnly && response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                failures.Add($"{route.Key} turned a friend away ({(int)response.StatusCode})");
        }

        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }

    [Fact]
    public async Task Every_write_route_refuses_a_request_without_the_csrf_header_even_with_a_valid_admin_session()
    {
        var failures = new List<string>();
        foreach (var route in Routes().Where(r => IsUnsafe(r.Method) && r.Pattern.StartsWith("api/", StringComparison.OrdinalIgnoreCase)))
        {
            var response = await Send(new HttpMethod(route.Method), route.Url, Admin, json: new { }, csrf: false);
            if (response.StatusCode != HttpStatusCode.Forbidden)
                failures.Add($"{route.Key} -> {(int)response.StatusCode}");
        }

        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_csrf_header_does_not_count_on_any_write_route(string value)
    {
        var failures = new List<string>();
        foreach (var route in Routes().Where(r => IsUnsafe(r.Method) && r.Pattern.StartsWith("api/", StringComparison.OrdinalIgnoreCase)))
        {
            var request = new HttpRequestMessage(new HttpMethod(route.Method), route.Url);
            request.Headers.Add("Cookie", $"rh_session={Admin}");
            request.Headers.TryAddWithoutValidation("X-Requested-With", value);
            var response = await Client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.Forbidden)
                failures.Add($"{route.Key} -> {(int)response.StatusCode}");
        }

        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }

    [Fact]
    public void Every_route_that_changes_something_uses_a_write_method_never_get()
    {
        // A GET can be triggered by an image tag or a link on any web page, so nothing that changes state may be a GET.
        var getsThatChangeThings = Routes().Where(r => r.Method == "GET"
            && Regex.IsMatch(r.Pattern, "(^|/)(create|delete|revoke|ignore|ignored|start|merge|approve|update|save|reset|pull-request|visibility)(/|$)", RegexOptions.IgnoreCase)
            && !r.Pattern.EndsWith("/draft") // reading the text a GitHub issue would have
            && !r.Pattern.Contains("github/callback")).Select(r => r.Key);

        Assert.Empty(getsThatChangeThings);
    }

    [Fact]
    public async Task Head_and_options_and_trace_never_do_more_than_get_would()
    {
        var failures = new List<string>();
        foreach (var route in Routes().Where(r => r.Method == "GET" && !Anonymous.Contains(r.Key)))
        {
            foreach (var method in new[] { HttpMethod.Head, HttpMethod.Options, HttpMethod.Trace })
            {
                var response = await Client.SendAsync(new HttpRequestMessage(method, route.Url));
                if ((int)response.StatusCode is >= 200 and < 300)
                    failures.Add($"{method} {route.Url} -> {(int)response.StatusCode} without a session");
            }
        }

        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }

    [Fact]
    public async Task Methods_a_route_does_not_declare_are_refused()
    {
        // Only the declared method works. A GET on a write route, or a DELETE on a read route, is a 405 or a 404, never a 2xx.
        var failures = new List<string>();
        foreach (var route in Routes().Where(r => r.Pattern.StartsWith("api/admin", StringComparison.OrdinalIgnoreCase)))
        {
            var declared = Routes().Where(r => r.Pattern == route.Pattern).Select(r => r.Method).ToHashSet();
            foreach (var other in new[] { "GET", "POST", "PUT", "DELETE", "PATCH" }.Where(m => !declared.Contains(m)))
            {
                var response = await Send(new HttpMethod(other), route.Url, Admin, json: IsUnsafe(other) ? new { } : null);
                if ((int)response.StatusCode is >= 200 and < 300)
                    failures.Add($"{other} {route.Url} -> {(int)response.StatusCode}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(" | ", failures));
    }
}

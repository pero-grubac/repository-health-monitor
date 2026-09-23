using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// The app holds five secrets that would each cause harm in the wrong hands: the scan token, the issues token, the fixes token, the
/// sign-in client secret and the signing secret. The app is run with a recognisable value in each, every route is called as every
/// kind of visitor (including ones that fail), and everything that comes back is searched for those values.
/// </summary>
public class SecretExposureTests : IDisposable
{
    private const string ScanToken = "SECRET-SCAN-TOKEN-4f9a1c7e0b2d";
    private const string IssuesToken = "SECRET-ISSUES-TOKEN-8d3b6a5c1e90";
    private const string FixesToken = "SECRET-FIXES-TOKEN-2a7e9c4b6d13";
    private const string ClientSecret = "SECRET-CLIENT-SECRET-5c1d8f0a3b7e";

    private static readonly string[] Secrets = [ScanToken, IssuesToken, FixesToken, ClientSecret, ApiFactory.TestSecret];

    private readonly ApiFactory _factory;
    private readonly HttpClient _client;
    private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _host;

    public SecretExposureTests()
    {
        _factory = new ApiFactory();
        var host = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("GitHub:Token", ScanToken);
            b.UseSetting("GitHub:IssuesToken", IssuesToken);
            b.UseSetting("GitHub:FixesToken", FixesToken);
            b.UseSetting("Auth:GitHub:ClientSecret", ClientSecret);
        });
        _client = host.CreateClient();
        _host = host;
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
        _factory.Dispose();
    }

    private string Admin => _host.Services.GetRequiredService<TokenService>().IssueAdmin(ApiFactory.AdminGitHubId, "pero-grubac").Token;

    private async Task<string> Friend()
    {
        var passcode = new Passcode { Label = "Anna", CodeHash = Guid.NewGuid().ToString("N"), ExpiresAt = DateTimeOffset.UtcNow.AddHours(6) };
        using (var scope = _host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RepoHealthMonitor.Api.Data.AppDbContext>();
            db.Passcodes.Add(passcode);
            await db.SaveChangesAsync();
        }
        return _host.Services.GetRequiredService<TokenService>().IssueFriend(passcode.Id, "Anna", passcode.ExpiresAt).Token;
    }

    /// <summary>Everything a response says: its status line, every header and the body.</summary>
    private static async Task<string> Everything(HttpResponseMessage response)
    {
        var text = new StringBuilder();
        text.Append((int)response.StatusCode).Append(' ').Append(response.ReasonPhrase).Append('\n');
        foreach (var header in response.Headers.Concat(response.Content.Headers))
            text.Append(header.Key).Append(": ").Append(string.Join(",", header.Value)).Append('\n');
        text.Append(await response.Content.ReadAsStringAsync());
        return text.ToString();
    }

    private async Task<List<string>> Sweep(string? session)
    {
        var leaks = new List<string>();
        foreach (var route in RouteCatalog.All(_host.Services).Where(r => r.Pattern != "api/auth/github/callback"))
        {
            foreach (var url in new[] { route.Url, route.UrlWith("999999"), route.UrlWith("abc") })
            {
                var request = new HttpRequestMessage(new HttpMethod(route.Method), url);
                if (session is not null) request.Headers.Add("Cookie", $"rh_session={session}");
                if (route.IsUnsafe)
                {
                    request.Headers.Add("X-Requested-With", "probe");
                    request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }

                var text = await Everything(await _client.SendAsync(request));
                leaks.AddRange(Secrets.Where(text.Contains).Select(s => $"{route.Key} ({url}) contained {s[..14]}…"));
            }
        }
        return leaks;
    }

    [Fact]
    public async Task No_response_to_a_guest_contains_any_secret()
    {
        var leaks = await Sweep(null);

        Assert.True(leaks.Count == 0, string.Join(" | ", leaks));
    }

    [Fact]
    public async Task No_response_to_a_friend_contains_any_secret()
    {
        var leaks = await Sweep(await Friend());

        Assert.True(leaks.Count == 0, string.Join(" | ", leaks));
    }

    [Fact]
    public async Task Not_even_the_admin_is_ever_sent_a_secret_on_any_route_including_the_ones_that_fail()
    {
        var leaks = await Sweep(Admin);

        Assert.True(leaks.Count == 0, string.Join(" | ", leaks));
    }

    [Fact]
    public async Task The_sign_in_redirect_and_its_cookie_hold_no_secret()
    {
        var noRedirect = _host.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await noRedirect.GetAsync("/api/auth/github/login");
        var text = await Everything(response);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain(ClientSecret, text);
        foreach (var secret in Secrets)
            Assert.DoesNotContain(secret, response.Headers.Location?.ToString() ?? "");
    }

    [Fact]
    public async Task The_session_cookie_holds_a_signed_token_and_never_the_key_that_signs_it()
    {
        var session = Admin;

        var payload = Encoding.UTF8.GetString(Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(session.Split('.')[1]));

        foreach (var secret in Secrets)
            Assert.DoesNotContain(secret, session + payload);
        Assert.DoesNotContain("token", payload, StringComparison.OrdinalIgnoreCase); // no GitHub token rides in the session either
        await Task.CompletedTask;
    }

    [Fact]
    public void The_options_that_hold_the_secrets_are_never_returned_by_any_data_transfer_object()
    {
        // No response type of the app has a property that could carry a token, a secret or a hash.
        var risky = typeof(Program).Assembly.GetTypes()
            .Where(t => t.Namespace == "RepoHealthMonitor.Api.Dtos")
            .SelectMany(t => t.GetProperties().Select(p => (Type: t.Name, p.Name)))
            .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "token|secret|password|hash|apikey", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(x => $"{x.Type}.{x.Name}")
            .ToList();

        Assert.True(risky.Count == 0, "properties that look like secrets: " + string.Join(", ", risky));
    }

    [Fact]
    public void The_configured_secrets_are_not_part_of_the_options_the_app_can_be_asked_to_show()
    {
        // There is no endpoint that dumps configuration, and the option classes are never serialised into a response.
        var routes = RouteCatalog.All(_host.Services).Select(r => r.Pattern);

        Assert.DoesNotContain(routes, p => System.Text.RegularExpressions.Regex.IsMatch(p, "config|settings|env|options|secrets|debug", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        _ = typeof(GitHubOptions);
    }
}

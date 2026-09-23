using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// A session cookie is a signed token, so by itself it stays valid until it expires: signing out only removed it from one
/// browser. These tests prove that a COPY of it (stolen from a browser, a backup, a log) dies when the admin signs out, and that
/// nobody else can sign the admin out.
/// </summary>
public class SessionRevocationTests : AdminApiTestBase
{
    private const string AdminRoute = "/api/admin/checks";

    private string Mint(int version, long? gitHubId = null) =>
        Factory.Services.GetRequiredService<TokenService>().IssueAdmin(gitHubId ?? ApiFactory.AdminGitHubId, "pero-grubac", version).Token;

    private async Task<int> CurrentVersion()
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AdminSessions>().CurrentVersionAsync();
    }

    private async Task<HttpStatusCode> Status(string session, string url = AdminRoute) => (await Send(HttpMethod.Get, url, session)).StatusCode;

    private Task<HttpResponseMessage> SignOut(string? session) => Send(HttpMethod.Post, "/api/auth/logout", session);

    // ---- signing out ends the session, wherever a copy of it is -------------------------------------

    [Fact]
    public async Task A_copy_of_the_admin_cookie_stops_working_when_the_admin_signs_out()
    {
        var cookie = Admin;
        var stolenCopy = cookie; // the same token, in an attacker's hands
        Assert.Equal(HttpStatusCode.OK, await Status(stolenCopy));

        var response = await SignOut(cookie);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(stolenCopy)); // this is the whole point
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(cookie));
    }

    [Fact]
    public async Task Signing_out_ends_every_admin_session_not_only_the_one_that_signed_out()
    {
        var laptop = Mint(await CurrentVersion());
        var phone = Mint(await CurrentVersion());
        var forgotten = Mint(await CurrentVersion());

        await SignOut(laptop);

        Assert.Equal(HttpStatusCode.Unauthorized, await Status(phone));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(forgotten));
    }

    [Fact]
    public async Task Every_admin_route_refuses_a_session_that_was_ended()
    {
        var old = Admin;
        await SignOut(old);

        foreach (var url in new[] { "/api/admin/checks", "/api/admin/repos", "/api/admin/issues", "/api/admin/passcodes", "/api/admin/rules", "/api/admin/reports", "/api/admin/scans", "/api/admin/analytics" })
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(old, url));

        // The write routes too, with the header that would let them through if the session were good.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/api/admin/scans", old)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/api/admin/issues/1/fix/pull-request", old)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, "/api/admin/issues/1/github", old)).StatusCode);
    }

    [Fact]
    public async Task After_signing_out_a_new_sign_in_works_and_the_old_sessions_stay_dead()
    {
        var old = Admin;
        await SignOut(old);

        var fresh = Mint(await CurrentVersion()); // what signing in again gives

        Assert.Equal(HttpStatusCode.OK, await Status(fresh));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(old));
    }

    [Fact]
    public async Task Each_sign_out_raises_the_version_by_one_and_only_the_admin_can_do_it()
    {
        Assert.Equal(1, await CurrentVersion());

        await SignOut(Admin);
        Assert.Equal(2, await CurrentVersion());

        await SignOut(Mint(2));
        Assert.Equal(3, await CurrentVersion());
    }

    [Fact]
    public async Task The_ended_session_is_a_guest_to_the_web_app_too()
    {
        var old = Admin;
        await SignOut(old);

        var me = await Send(HttpMethod.Get, "/api/auth/me", old);

        Assert.Contains("\"role\":\"guest\"", await me.Content.ReadAsStringAsync());
    }

    // ---- nobody else can sign the admin out --------------------------------------------------------

    [Fact]
    public async Task A_guest_signing_out_does_not_end_the_admins_session()
    {
        var admin = Admin;

        Assert.Equal(HttpStatusCode.NoContent, (await SignOut(null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await Status(admin));
        Assert.Equal(1, await CurrentVersion());
    }

    [Fact]
    public async Task A_friend_signing_out_does_not_end_the_admins_session()
    {
        var admin = Admin;
        var friend = await Friend();

        Assert.Equal(HttpStatusCode.NoContent, (await SignOut(friend)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await Status(admin));
        Assert.Equal(1, await CurrentVersion());
    }

    [Fact]
    public async Task A_forged_or_garbage_cookie_cannot_sign_the_admin_out()
    {
        var admin = Admin;
        var forged = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "repohealth-api", Audience = "repohealth-web", Expires = DateTime.UtcNow.AddHours(1),
            Claims = new Dictionary<string, object> { ["sub"] = ApiFactory.AdminGitHubId.ToString(), ["role"] = "admin", ["ver"] = "1" },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes("an-attackers-own-guess-of-the-secret-xxxxxxxx")), SecurityAlgorithms.HmacSha256),
        });

        foreach (var cookie in new[] { forged, "garbage", "a.b.c", new string('x', 5000) })
            Assert.Equal(HttpStatusCode.NoContent, (await SignOut(cookie)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await Status(admin)); // none of that ended the real session
        Assert.Equal(1, await CurrentVersion());
    }

    [Fact]
    public async Task Signing_out_without_the_csrf_header_does_nothing_so_another_site_cannot_log_the_admin_out()
    {
        var admin = Admin;

        var response = await Send(HttpMethod.Post, "/api/auth/logout", admin, csrf: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Status(admin));
        Assert.Equal(1, await CurrentVersion());
    }

    // ---- a token must match what the server knows now ----------------------------------------------

    [Fact]
    public async Task A_token_from_a_version_the_server_has_not_reached_is_refused()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(Mint(2)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(Mint(999)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(Mint(0)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(Mint(-1)));
    }

    [Fact]
    public async Task A_correctly_signed_admin_token_with_no_version_is_refused()
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "repohealth-api", Audience = "repohealth-web", Expires = DateTime.UtcNow.AddHours(1),
            Claims = new Dictionary<string, object> { ["sub"] = ApiFactory.AdminGitHubId.ToString(), ["name"] = "x", ["role"] = "admin" },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.TestSecret)), SecurityAlgorithms.HmacSha256),
        });

        Assert.Equal(HttpStatusCode.Unauthorized, await Status(token));
    }

    [Fact]
    public async Task A_correctly_signed_token_for_any_other_github_account_is_never_the_admin()
    {
        foreach (var id in new long[] { 1, 42, ApiFactory.AdminGitHubId + 1, ApiFactory.AdminGitHubId - 1, 0, -1 })
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(Mint(1, id)));
    }

    [Fact]
    public async Task Taking_the_admin_off_the_allow_list_ends_their_sessions_at_once()
    {
        var session = Admin;
        Assert.Equal(HttpStatusCode.OK, await Status(session));

        // The same app, restarted with a different allowed account: the old admin's cookie no longer works, though it has not expired.
        using var moved = new ApiFactory().WithWebHostBuilder(b => b.UseSetting("Auth:GitHub:AllowedUserId", "555"));
        using var client = moved.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, AdminRoute);
        request.Headers.Add("Cookie", $"rh_session={session}");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task The_friend_role_can_never_be_upgraded_by_adding_an_admin_role_to_a_friend_token()
    {
        // A friend token whose payload claims to be an admin too. Its signature no longer matches, so it is refused outright.
        var friend = await Friend();
        var parts = friend.Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("\"role\":\"friend\"", "\"role\":\"admin\"");
        var tampered = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        Assert.Equal(HttpStatusCode.Unauthorized, await Status(tampered));
    }

    [Fact]
    public async Task Sessions_created_by_the_real_sign_in_flow_are_ended_by_signing_out_too()
    {
        // Sign in through the app's own OAuth callback, exactly as the admin does.
        var cookie = await SignInThroughGitHubAsync();
        Assert.Equal(HttpStatusCode.OK, await Status(cookie));

        await SignOut(cookie);

        Assert.Equal(HttpStatusCode.Unauthorized, await Status(cookie));
    }

    /// <summary>Runs the sign-in flow against the fake GitHub and returns the session cookie the admin ends up with.</summary>
    private async Task<string> SignInThroughGitHubAsync()
    {
        using var noRedirect = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

        var login = await noRedirect.GetAsync("/api/auth/github/login");
        var state = System.Web.HttpUtility.ParseQueryString(login.Headers.Location!.Query)["state"]!;
        var oauthCookie = login.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("rh_oauth=")).Split(';')[0];

        var callback = new HttpRequestMessage(HttpMethod.Get, $"/api/auth/github/callback?code=good-code&state={Uri.EscapeDataString(state)}");
        callback.Headers.Add("Cookie", oauthCookie);
        var done = await noRedirect.SendAsync(callback);

        Assert.Equal("/admin", done.Headers.Location?.ToString());
        return done.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("rh_session=")).Split(';')[0]["rh_session=".Length..];
    }
}

/// <summary>
/// The signing secret protects every session. Anyone who is signed in (a friend is) can read their own signed cookie and try
/// guesses against it offline, so a secret a person could have typed is the weakest link in the whole app.
/// </summary>
public class SigningSecretStrengthTests
{
    private static string Try(string secret)
    {
        using var factory = new ApiFactory(secret);
        try
        {
            factory.CreateClient().Dispose();
            return "";
        }
        catch (Exception ex)
        {
            return ex.ToString();
        }
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // long, but one character
    [InlineData("abababababababababababababababababababab")]
    [InlineData("0123456789012345678901234567890123456789")] // ten different characters
    [InlineData("passwordpasswordpasswordpasswordpassword")] // a word repeated: eight different characters
    [InlineData("changemechangemechangemechangemechangeme")]
    public void A_long_but_guessable_secret_is_refused_and_the_error_says_how_to_make_a_good_one(string secret)
    {
        var error = Try(secret);

        Assert.Contains("too repetitive", error);
        Assert.Contains("openssl rand -base64 48", error);
    }

    [Theory]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH")]
    [InlineData("Rk3vQ9xLm2Zt7PaW5nHc8YdF1uBs6JeG0oXiVqKzAtMwNyU4")] // what `openssl rand -base64 48` looks like
    [InlineData("a1b2c3d4e5f6g7h8a1b2c3d4e5f6g7h8a1b2c3d4")] // exactly twelve different characters is the least accepted
    public void A_secret_with_enough_variety_is_accepted(string secret)
    {
        Assert.Equal("", Try(secret));
    }

    [Fact]
    public void The_random_secret_a_development_run_makes_for_itself_is_always_strong()
    {
        for (var i = 0; i < 200; i++)
        {
            var secret = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
            Assert.True(AuthOptions.IsStrongSecret(secret));
        }
    }

    [Fact]
    public void The_limit_is_a_number_of_different_characters_not_only_a_length()
    {
        Assert.False(AuthOptions.IsStrongSecret(new string('a', 500)));
        Assert.False(AuthOptions.IsStrongSecret("short-but-varied-1234"));
        Assert.True(AuthOptions.IsStrongSecret("abcdefghijkl" + new string('m', 30)));
    }
}

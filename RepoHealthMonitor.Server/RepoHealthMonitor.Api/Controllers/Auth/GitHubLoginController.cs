using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Controllers.Auth;

/// <summary>
/// Admin sign-in with GitHub (OAuth authorization code flow with state and PKCE).
/// Only the one configured GitHub account becomes admin, identified by its numeric id.
/// </summary>
[ApiController]
[Route("api/auth/github")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.OAuth)]
public class GitHubLoginController(
    IOptions<AuthOptions> options,
    OAuthStateProtector protector,
    OAuthCookie oauthCookie,
    IGitHubOAuthClient github,
    TokenService tokens,
    SessionCookie sessionCookie,
    AdminSessions adminSessions,
    ILogger<GitHubLoginController> log) : ControllerBase
{
    /// <summary>Where a successful login lands, and where every failure goes (with an error code to explain).</summary>
    public const string SuccessPath = "/admin";
    public const string FailurePath = "/admin/login";

    public static class Errors
    {
        public const string Denied = "denied";           // the user pressed Cancel on GitHub
        public const string Expired = "expired";         // no valid login attempt: bad, missing or old state
        public const string Failed = "failed";           // GitHub would not confirm the login
        public const string Forbidden = "forbidden";     // a real GitHub account, but not the admin
        public const string Unavailable = "unavailable"; // sign-in is not configured
    }

    private GitHubLoginSettings Settings => options.Value.GitHub;

    private IActionResult Fail(string error) => LocalRedirect($"{FailurePath}?error={error}");

    /// <summary>Starts a login: remember a random state and PKCE secret in a cookie, then send the browser to GitHub.</summary>
    [HttpGet("login")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Login()
    {
        if (!Settings.IsConfigured)
            return Fail(Errors.Unavailable);

        var attempt = new OAuthAttempt(State: OAuthStateProtector.NewToken(), Verifier: OAuthStateProtector.NewToken());
        oauthCookie.Set(Response, protector.Protect(attempt));

        // No redirect_uri (GitHub uses the one registered on the app) and no scope (the id and login are public),
        // so there is nothing to mismatch and the token could not do anything useful anyway.
        var url = QueryHelpers.AddQueryString(GitHubOAuthClient.AuthorizeUrl, new Dictionary<string, string?>
        {
            ["client_id"] = Settings.ClientId,
            ["state"] = attempt.State,
            ["code_challenge"] = OAuthStateProtector.ChallengeFor(attempt.Verifier),
            ["code_challenge_method"] = "S256",
            ["allow_signup"] = "false",
        });
        return Redirect(url);
    }

    /// <summary>Where GitHub sends the browser back. Verifies the attempt, the user, and only then creates a session.</summary>
    [HttpGet("callback")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Callback(
        [FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken ct)
    {
        if (!Settings.IsConfigured)
            return Fail(Errors.Unavailable);

        // A login attempt is single use: whatever happens next, this one is spent.
        var cookieValue = Request.Cookies[OAuthCookie.Name];
        oauthCookie.Clear(Response);

        if (!string.IsNullOrEmpty(error))
            return Fail(Errors.Denied);

        var attempt = protector.Unprotect(cookieValue);
        if (attempt is null || !SameSecret(attempt.State, state))
        {
            log.LogWarning("Admin login rejected: state missing, mismatched or expired");
            return Fail(Errors.Expired);
        }

        if (string.IsNullOrEmpty(code))
            return Fail(Errors.Failed);

        var accessToken = await github.ExchangeCodeAsync(code, attempt.Verifier, ct);
        if (accessToken is null)
            return Fail(Errors.Failed);

        // The access token is used once, to ask who this is, and then dropped. It is never stored or logged.
        var user = await github.GetUserAsync(accessToken, ct);
        if (user is null)
            return Fail(Errors.Failed);

        if (user.Id != Settings.AllowedUserId)
        {
            log.LogWarning("Admin login refused for GitHub user {Login} (id {Id})", user.Login, user.Id);
            return Fail(Errors.Forbidden);
        }

        // The login name shown comes from GitHub now, so a renamed account still works: the id is what counts.
        sessionCookie.Set(Response, tokens.IssueAdmin(user.Id, user.Login, await adminSessions.CurrentVersionAsync(ct)));
        log.LogInformation("Admin signed in as {Login}", user.Login);
        return LocalRedirect(SuccessPath);
    }

    /// <summary>Constant-time comparison, so response time never hints at how much of the state was right.</summary>
    private static bool SameSecret(string expected, string? actual) =>
        actual is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
}

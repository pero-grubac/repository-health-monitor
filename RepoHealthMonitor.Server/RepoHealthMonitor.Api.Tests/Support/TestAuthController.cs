using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>
/// Endpoints that exist only in tests, so the authentication pipeline can be exercised end to end
/// before the real friend and admin endpoints exist. Registered by <see cref="ApiFactory"/>.
/// </summary>
[ApiController]
[Route("test")]
public class TestAuthController(TokenService tokens, SessionCookie cookie) : ControllerBase
{
    [HttpGet("public")]
    [AllowAnonymous]
    public IActionResult Public() => Ok("public");

    [HttpGet("friend")]
    [Authorize(Policy = Policies.Friend)]
    public IActionResult Friend() => Ok(User.Identity!.Name);

    [HttpGet("admin")]
    [Authorize(Policy = Policies.Admin)]
    public IActionResult Admin() => Ok(User.Identity!.Name);

    /// <summary>Deliberately says nothing about who may call it. The app must refuse it to anyone who is not signed in.</summary>
    [HttpGet("undecorated")]
    public IActionResult Undecorated() => Ok("reached");

    [HttpGet("boom")]
    [AllowAnonymous]
    public IActionResult Boom() => throw new InvalidOperationException("boom-secret-message");

    /// <summary>Logs in as an admin the same way the real login will, so cookie attributes can be inspected.</summary>
    [HttpPost("session/admin")]
    [AllowAnonymous]
    public IActionResult LoginAdmin()
    {
        cookie.Set(Response, tokens.IssueAdmin(ApiFactory.AdminGitHubId, "pero-grubac"));
        return NoContent();
    }
}

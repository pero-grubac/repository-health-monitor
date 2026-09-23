using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Controllers.Auth;

/// <param name="Role">"guest", "friend" or "admin".</param>
public record SessionDto(string Role, string? Name, DateTimeOffset? ExpiresAt);

[ApiController]
[Route("api/auth")]
public class AuthController(SessionCookie cookie, AdminSessions adminSessions, ILogger<AuthController> log) : ControllerBase
{
    /// <summary>
    /// Who am I? The session cookie is httpOnly, so the web app cannot read it and has to ask.
    /// Never fails: no session, or an expired or revoked one, simply means guest.
    /// </summary>
    [HttpGet("me")]
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public SessionDto Me()
    {
        if (User.Identity?.IsAuthenticated != true)
            return new SessionDto("guest", null, null);

        var role = User.IsInRole(Roles.Admin) ? Roles.Admin : Roles.Friend;
        var exp = User.FindFirstValue("exp");
        DateTimeOffset? expiresAt = long.TryParse(exp, out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

        return new SessionDto(role, User.Identity.Name, expiresAt);
    }

    /// <summary>
    /// Signs out. For the admin this also ends EVERY admin session, not just this browser's: the session cookie is a signed
    /// token that would otherwise stay valid until it expires, so a copy stolen from a browser would survive signing out.
    /// A guest or a friend signing out changes nothing else, and cannot end the admin's session.
    /// </summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (User.IsInRole(Roles.Admin))
        {
            await adminSessions.EndAllAsync(ct);
            log.LogInformation("Admin signed out; every admin session was ended");
        }

        cookie.Clear(Response);
        return NoContent();
    }
}

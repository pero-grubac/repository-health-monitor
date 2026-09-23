using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Controllers.Auth;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Friend;

[ApiController]
[Route("api/friend/session")]
public class FriendSessionController(PasscodeService passcodes, TokenService tokens, SessionCookie cookie) : ControllerBase
{
    /// <summary>
    /// Trade a passcode for a friend session (a cookie). Rate limited per client, and every failure looks
    /// the same, so it cannot be used to find out which passcodes exist or why one was refused.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PasscodeRedeem)]
    public async Task<ActionResult<SessionDto>> Redeem(RedeemPasscodeRequest request, CancellationToken ct)
    {
        var passcode = await passcodes.RedeemAsync(request.Code, ct);
        if (passcode is null)
        {
            return Problem(
                title: "Invalid passcode",
                detail: "That passcode is not valid. It may have expired or been revoked.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var session = tokens.IssueFriend(passcode.Id, passcode.Label, passcode.ExpiresAt);
        cookie.Set(Response, session);
        return new SessionDto(Roles.Friend, passcode.Label, session.ExpiresAt);
    }
}

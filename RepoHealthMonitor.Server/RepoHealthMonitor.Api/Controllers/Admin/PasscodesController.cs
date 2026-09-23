using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/passcodes")]
[Authorize(Policy = Policies.Admin)]
public class PasscodesController(PasscodeService passcodes) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<PasscodeDto>> List(CancellationToken ct) =>
        (await passcodes.ListAsync(ct)).Select(ToDto);

    [HttpPost]
    public async Task<ActionResult<CreatedPasscodeDto>> Create(CreatePasscodeRequest request, CancellationToken ct)
    {
        var (passcode, code) = await passcodes.CreateAsync(request.Label, request.Hours, ct);

        // The one and only time the plaintext code leaves the server.
        Response.Headers.CacheControl = "no-store";
        return Created($"/api/admin/passcodes/{passcode.Id}",
            new CreatedPasscodeDto(passcode.Id, passcode.Label, code, passcode.ExpiresAt));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Revoke(int id, CancellationToken ct) =>
        await passcodes.RevokeAsync(id, ct) ? NoContent() : NotFound();

    private PasscodeDto ToDto(Passcode p) =>
        new(p.Id, p.Label, p.CreatedAt, p.ExpiresAt, p.LastUsedAt, p.RedeemCount, passcodes.StatusOf(p));
}

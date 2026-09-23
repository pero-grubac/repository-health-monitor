using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Dtos;

namespace RepoHealthMonitor.Api.Controllers.Admin;

/// <summary>
/// The checks the scanner runs. The web app reads this for filter lists and the rules screen, so a new
/// checker appears there without any change to the web app.
/// </summary>
[ApiController]
[Route("api/admin/checks")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ChecksController(IEnumerable<IChecker> checkers) : ControllerBase
{
    [HttpGet]
    public IEnumerable<CheckInfoDto> List() =>
        checkers.Select(c => new CheckInfoDto(c.Key, c.Name, c.Defaults.MaxScore, c.Defaults.Severity));
}

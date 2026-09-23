using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Admin;

/// <summary>
/// Scan rules: one global set, plus an optional set per repository that replaces it for that repository.
/// Saving never rewrites past results; the rules apply from the next scan.
/// </summary>
[ApiController]
[Route("api/admin/rules")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class RulesController(AppDbContext db, RuleService rules, IEnumerable<IChecker> checkers) : ControllerBase
{
    // ---- global ------------------------------------------------------------------------------------

    [HttpGet]
    public async Task<RulesResponse> Get(CancellationToken ct)
    {
        var global = await rules.GetGlobalAsync(ct);

        var overrides = await (
                from rule in db.RuleConfigs
                where rule.RepositoryId != null
                join repo in db.Repositories on rule.RepositoryId equals repo.Id
                select new { repo.Id, repo.Name })
            .ToListAsync(ct);

        return new RulesResponse(
            RuleSetMapper.ToDto(global),
            RuleSetMapper.AvailableSections,
            overrides.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).Select(o => new RuleOverrideDto(o.Id, o.Name)).ToList());
    }

    [HttpPut]
    public async Task<ActionResult<RuleSetDto>> SaveGlobal(RuleSetDto request, CancellationToken ct)
    {
        if (Invalid(request) is { } problem) return problem;

        var global = await rules.GetGlobalAsync(ct);
        RuleSetMapper.Apply(request, global, checkers);
        await db.SaveChangesAsync(ct);

        return RuleSetMapper.ToDto(global);
    }

    // ---- per repository ----------------------------------------------------------------------------

    [HttpGet("repos/{id:int}")]
    public async Task<ActionResult<RepoRulesResponse>> GetForRepo(int id, CancellationToken ct)
    {
        if (!await db.Repositories.AnyAsync(r => r.Id == id, ct))
            return NotFound();

        var global = await rules.GetGlobalAsync(ct);
        var own = await db.RuleConfigs.FirstOrDefaultAsync(r => r.RepositoryId == id, ct);

        return new RepoRulesResponse(own is not null, RuleSetMapper.ToDto(own ?? global), RuleSetMapper.ToDto(global));
    }

    /// <summary>Gives a repository its own rules, or replaces them. The whole set is stored: it is not merged with the global rules.</summary>
    [HttpPut("repos/{id:int}")]
    public async Task<ActionResult<RuleSetDto>> SaveForRepo(int id, RuleSetDto request, CancellationToken ct)
    {
        if (!await db.Repositories.AnyAsync(r => r.Id == id, ct))
            return NotFound();
        if (Invalid(request) is { } problem) return problem;

        var own = await db.RuleConfigs.FirstOrDefaultAsync(r => r.RepositoryId == id, ct);
        if (own is null)
        {
            own = new RuleConfig { RepositoryId = id };
            db.RuleConfigs.Add(own);
        }

        RuleSetMapper.Apply(request, own, checkers);
        await db.SaveChangesAsync(ct);

        return RuleSetMapper.ToDto(own);
    }

    /// <summary>Back to the global rules. Harmless when the repository had none of its own.</summary>
    [HttpDelete("repos/{id:int}")]
    public async Task<IActionResult> ResetForRepo(int id, CancellationToken ct)
    {
        if (!await db.Repositories.AnyAsync(r => r.Id == id, ct))
            return NotFound();

        var own = await db.RuleConfigs.FirstOrDefaultAsync(r => r.RepositoryId == id, ct);
        if (own is not null)
        {
            db.RuleConfigs.Remove(own);
            await db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    private ActionResult? Invalid(RuleSetDto request)
    {
        var errors = RuleSetMapper.Validate(request, checkers);
        return errors.Count == 0 ? null : ValidationProblem(new ValidationProblemDetails(errors));
    }
}

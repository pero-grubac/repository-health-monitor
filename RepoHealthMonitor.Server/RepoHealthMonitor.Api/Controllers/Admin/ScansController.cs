using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/scans")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ScansController(AppDbContext db, ScanCoordinator coordinator) : ControllerBase
{
    /// <summary>
    /// Issue events of a scan share its timestamp (the scanner reads the clock once per repository), so they
    /// are matched to a result by time. A second of slack absorbs database rounding; scans of the same
    /// repository are never that close together because only one scan runs at a time.
    /// </summary>
    private static readonly TimeSpan MatchTolerance = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Starts a scan in the background. 202 with the run id to poll at <c>GET /api/admin/scans/{id}</c>,
    /// or 409 when a scan is already running.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Start(CancellationToken ct)
    {
        var runId = await coordinator.TryStartAsync(TriggerType.Manual, ct);
        if (runId is null)
            return Problem(title: "A scan is already running", detail: "Wait for it to finish, then try again.",
                statusCode: StatusCodes.Status409Conflict);

        return Accepted($"/api/admin/scans/{runId}", new StartedScanDto(runId.Value));
    }

    /// <summary>The most recent runs, newest first.</summary>
    [HttpGet]
    public async Task<IEnumerable<ScanRunDto>> List([FromQuery, Range(1, 100)] int limit = 30, CancellationToken ct = default)
    {
        // One extra run, so the oldest one shown can still be compared with the run before it.
        var runs = (await db.ScanRuns.ToListAsync(ct))
            .OrderByDescending(r => r.StartedAt)
            .Take(limit + 1)
            .ToList();

        var runIds = runs.Select(r => r.Id).ToList();
        var averages = (await db.ScanResults
                .Where(s => runIds.Contains(s.ScanRunId))
                .Select(s => new { s.ScanRunId, s.HealthScore })
                .ToListAsync(ct))
            .GroupBy(s => s.ScanRunId)
            .ToDictionary(g => g.Key, g => (int)Math.Round(g.Average(s => s.HealthScore), MidpointRounding.AwayFromZero));

        int? AverageOf(ScanRun r) => averages.TryGetValue(r.Id, out var avg) ? avg : null;

        return runs.Take(limit).Select((run, i) =>
        {
            var previous = runs.ElementAtOrDefault(i + 1);
            var average = AverageOf(run);
            var before = previous is null ? null : AverageOf(previous);
            return ToDto(run, average, average is not null && before is not null ? average - before : null);
        }).ToList();
    }

    /// <summary>One run with its per-repository results: score, change since the last scan, and issues opened and closed.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ScanRunDetailDto>> Get(int id, CancellationToken ct)
    {
        var run = await db.ScanRuns.FindAsync([id], ct);
        if (run is null)
            return NotFound();

        var results = await db.ScanResults
            .Where(s => s.ScanRunId == id)
            .Include(s => s.Repository)
            .ToListAsync(ct);

        var repoIds = results.Select(r => r.RepositoryId).ToList();

        // Earlier scores and the issue events of these repositories, for "change" and "opened / closed".
        var earlier = await db.ScanResults
            .Where(s => repoIds.Contains(s.RepositoryId) && s.ScanRunId != id)
            .Select(s => new { s.RepositoryId, s.HealthScore, s.ScannedAt })
            .ToListAsync(ct);
        var issues = await db.Issues
            .Where(i => repoIds.Contains(i.RepositoryId))
            .ToListAsync(ct);

        bool Same(DateTimeOffset? a, DateTimeOffset b) => a is not null && (a.Value - b).Duration() <= MatchTolerance;

        var dtos = results
            .OrderBy(r => r.Repository.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r =>
            {
                var previous = earlier
                    .Where(e => e.RepositoryId == r.RepositoryId && e.ScannedAt < r.ScannedAt)
                    .OrderByDescending(e => e.ScannedAt)
                    .FirstOrDefault();

                return new ScanResultDto(
                    r.RepositoryId,
                    r.Repository.Name,
                    r.HealthScore,
                    ScoreCalculator.StatusFor(r.HealthScore),
                    previous is null ? null : r.HealthScore - previous.HealthScore,
                    issues.Count(i => i.RepositoryId == r.RepositoryId && Same(i.OpenedAt, r.ScannedAt)),
                    issues.Count(i => i.RepositoryId == r.RepositoryId && Same(i.ClosedAt, r.ScannedAt)));
            })
            .ToList();

        var average = results.Count == 0 ? (int?)null : (int)Math.Round(results.Average(r => r.HealthScore), MidpointRounding.AwayFromZero);

        // Compared with the run just before this one, the same as the list does.
        var previousRun = (await db.ScanRuns.Where(r => r.Id != id).ToListAsync(ct))
            .Where(r => r.StartedAt < run.StartedAt)
            .OrderByDescending(r => r.StartedAt)
            .FirstOrDefault();
        int? previousAverage = null;
        if (previousRun is not null)
        {
            var scores = await db.ScanResults.Where(s => s.ScanRunId == previousRun.Id).Select(s => s.HealthScore).ToListAsync(ct);
            if (scores.Count > 0)
                previousAverage = (int)Math.Round(scores.Average(), MidpointRounding.AwayFromZero);
        }

        return new ScanRunDetailDto(
            ToDto(run, average, average is not null && previousAverage is not null ? average - previousAverage : null), dtos);
    }

    private static ScanRunDto ToDto(ScanRun r, int? average, int? averageChange) => new(
        r.Id, r.TriggerType, r.Status, r.StartedAt, r.FinishedAt,
        r.FinishedAt is null ? null : Math.Round((r.FinishedAt.Value - r.StartedAt).TotalSeconds, 1),
        r.RepositoriesScanned, r.RepositoriesFailed, r.ErrorMessage, average, averageChange);
}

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
[Route("api/admin/analytics")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AnalyticsController(AppDbContext db, TimeProvider clock) : ControllerBase
{
    /// <param name="days">How far back to look. The default is 8 weeks.</param>
    [HttpGet]
    public async Task<AnalyticsDto> Get([FromQuery, Range(7, 365)] int days = 56, CancellationToken ct = default)
    {
        var to = clock.GetUtcNow();
        var from = to.AddDays(-days);

        // Average score per completed scan in the period.
        var runs = (await db.ScanRuns.Where(r => r.Status == ScanStatus.Completed).ToListAsync(ct))
            .Where(r => r.StartedAt >= from)
            .OrderBy(r => r.StartedAt)
            .ToList();
        var runIds = runs.Select(r => r.Id).ToList();

        var results = await db.ScanResults
            .Where(s => runIds.Contains(s.ScanRunId))
            .Select(s => new { s.ScanRunId, s.RepositoryId, s.HealthScore, s.ScannedAt })
            .ToListAsync(ct);

        var trend = runs
            .Select(run =>
            {
                var scores = results.Where(r => r.ScanRunId == run.Id).Select(r => r.HealthScore).ToList();
                return scores.Count == 0
                    ? null
                    : new TrendPointDto(run.Id, run.StartedAt, (int)Math.Round(scores.Average(), MidpointRounding.AwayFromZero), scores.Count);
            })
            .OfType<TrendPointDto>()
            .ToList();

        // Who improved most: last score minus first score inside the period, for repositories scanned at least twice.
        var repos = await db.Repositories.ToListAsync(ct);
        var names = repos.ToDictionary(r => r.Id, r => r.Name);
        var best = results
            .GroupBy(r => r.RepositoryId)
            .Where(g => g.Count() >= 2)
            .Select(g =>
            {
                var ordered = g.OrderBy(r => r.ScannedAt).ToList();
                return new MostImprovedDto(g.Key, names.GetValueOrDefault(g.Key, "unknown"), ordered[^1].HealthScore - ordered[0].HealthScore);
            })
            .Where(m => m.Change > 0)
            .OrderByDescending(m => m.Change)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        var issues = await db.Issues.Where(i => i.Repository.IsTracked).ToListAsync(ct);

        var tracked = repos.Where(r => r.IsTracked).ToList();
        var scored = tracked.Where(r => r.LatestScore is not null).ToList();
        int Count(HealthStatus s) => scored.Count(r => ScoreCalculator.StatusFor(r.LatestScore!.Value) == s);

        return new AnalyticsDto(
            Days: days,
            From: from,
            To: to,
            AverageScore: scored.Count == 0 ? null : (int)Math.Round(scored.Average(r => r.LatestScore!.Value), MidpointRounding.AwayFromZero),
            AverageScoreChange: trend.Count >= 2 ? trend[^1].AverageScore - trend[0].AverageScore : null,
            TotalScans: runs.Count,
            IssuesOpened: issues.Count(i => i.OpenedAt >= from),
            IssuesClosed: issues.Count(i => i.ClosedAt is not null && i.ClosedAt >= from),
            MostImproved: best,
            Trend: trend,
            Distribution: new StatusDistributionDto(
                Count(HealthStatus.Passing), Count(HealthStatus.Warning), Count(HealthStatus.Critical),
                tracked.Count - scored.Count),
            RepoScores: scored
                .OrderByDescending(r => r.LatestScore)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new RepoScoreDto(r.Id, r.Name, r.LatestScore!.Value, ScoreCalculator.StatusFor(r.LatestScore.Value)))
                .ToList());
    }
}

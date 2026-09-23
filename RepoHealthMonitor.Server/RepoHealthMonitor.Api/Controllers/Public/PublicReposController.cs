using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Public;

/// <summary>Anonymous access. Shows only repositories the admin made public and that are still tracked.</summary>
[ApiController]
[Route("api/public/repos")]
// The data changes about weekly, so let browsers and the CDN reuse a response for a few minutes.
[AllowAnonymous]
[ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
public class PublicReposController(AppDbContext db) : ControllerBase
{
    /// <summary>Most scores shown in a repository's history chart.</summary>
    private const int HistoryLength = 12;

    private IQueryable<Repository> Visible => db.Repositories.VisibleToGuests();

    [HttpGet]
    public async Task<PublicReposResponse> List(CancellationToken ct)
    {
        var repos = (await Visible.ToListAsync(ct))
            .OrderByDescending(r => r.LatestScore ?? -1)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var scored = repos.Where(r => r.LatestScore is not null).Select(r => r.LatestScore!.Value).ToList();
        int Count(HealthStatus s) => scored.Count(score => ScoreCalculator.StatusFor(score) == s);

        var summary = new PublicSummaryDto(
            repos.Count,
            scored.Count == 0 ? null : (int)Math.Round(scored.Average(), MidpointRounding.AwayFromZero),
            Count(HealthStatus.Passing),
            Count(HealthStatus.Warning),
            Count(HealthStatus.Critical),
            repos.Max(r => r.LastScannedAt));

        return new PublicReposResponse(summary, repos.Select(PublicRepoDto.From).ToList());
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PublicRepoDetailDto>> Get(int id, CancellationToken ct)
    {
        // Hidden and nonexistent look the same, so guests cannot probe for repositories.
        var repo = await Visible.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (repo is null)
            return NotFound();

        var recent = await db.ScanResults
            .Where(s => s.RepositoryId == id)
            .OrderByDescending(s => s.ScannedAt)
            .Take(HistoryLength)
            .Select(s => new ScorePointDto(s.ScannedAt, s.HealthScore))
            .ToListAsync(ct);

        // Newest first for the query, oldest first for a chart.
        recent.Reverse();
        return new PublicRepoDetailDto(PublicRepoDto.From(repo), recent);
    }
}

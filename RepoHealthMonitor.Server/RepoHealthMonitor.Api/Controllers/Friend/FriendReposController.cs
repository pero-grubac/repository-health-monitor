using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Friend;

/// <summary>Friends (and the admin) see more than guests: check breakdowns, issues and history.</summary>
[ApiController]
[Route("api/friend/repos")]
[Authorize(Policy = Policies.Friend)]
// Personal to whoever is logged in, and access can be revoked at any moment: never cache it anywhere.
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class FriendReposController(AppDbContext db, RepositoryDetailService details) : ControllerBase
{
    private const int HistoryLength = 12;
    private const int RecentlyClosedCount = 5;

    private IQueryable<Repository> Visible => db.Repositories.VisibleToFriends();

    [HttpGet]
    public async Task<FriendReposResponse> List(CancellationToken ct)
    {
        var repos = (await Visible.ToListAsync(ct))
            .OrderByDescending(r => r.LatestScore ?? -1)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var ids = repos.Select(r => r.Id).ToList();
        var openCounts = (await db.Issues
                .Where(i => i.ClosedAt == null && i.IgnoredAt == null && ids.Contains(i.RepositoryId))
                .Select(i => i.RepositoryId)
                .ToListAsync(ct))
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());

        var dtos = repos.Select(r => ToDto(r, openCounts.GetValueOrDefault(r.Id))).ToList();

        var scored = repos.Where(r => r.LatestScore is not null).Select(r => r.LatestScore!.Value).ToList();
        int Count(HealthStatus s) => scored.Count(score => ScoreCalculator.StatusFor(score) == s);

        var summary = new FriendSummaryDto(
            repos.Count,
            scored.Count == 0 ? null : (int)Math.Round(scored.Average(), MidpointRounding.AwayFromZero),
            Count(HealthStatus.Passing),
            Count(HealthStatus.Warning),
            Count(HealthStatus.Critical),
            dtos.Sum(d => d.OpenIssues),
            repos.Max(r => r.LastScannedAt));

        return new FriendReposResponse(summary, dtos);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<FriendRepoDetailDto>> Get(int id, CancellationToken ct)
    {
        // Hidden and nonexistent look the same.
        var repo = await Visible.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (repo is null)
            return NotFound();

        var parts = await details.LoadAsync(id, HistoryLength, RecentlyClosedCount, ct);
        return new FriendRepoDetailDto(ToDto(repo, parts.OpenIssues.Count), parts.Checks, parts.OpenIssues, parts.RecentlyClosed, parts.History);
    }

    private static FriendRepoDto ToDto(Repository r, int openIssues) => new(
        r.Id, r.Name, r.Description, r.Language, r.HtmlUrl, r.LatestScore,
        r.LatestScore is null ? null : ScoreCalculator.StatusFor(r.LatestScore.Value),
        r.LastScannedAt, openIssues);
}

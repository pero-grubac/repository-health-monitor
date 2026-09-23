using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Admin;

/// <summary>Every repository, whatever its visibility, with the flags that control it.</summary>
[ApiController]
[Route("api/admin/repos")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ReposController(AppDbContext db, RepositoryDetailService details) : ControllerBase
{
    private const int HistoryLength = 26;   // half a year of weekly scans
    private const int RecentlyClosedCount = 20;

    [HttpGet]
    public async Task<AdminReposResponse> List(CancellationToken ct)
    {
        var repos = (await db.Repositories.ToListAsync(ct))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Open and not ignored. A repository that is not scanned has no issues to speak of: they are hidden, not closed.
        var openCounts = (await db.Issues.Where(i => i.ClosedAt == null && i.IgnoredAt == null && i.Repository.IsTracked).Select(i => i.RepositoryId).ToListAsync(ct))
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());
        var changes = await ScoreChangesAsync(ct);

        var dtos = repos.Select(r => ToDto(r, openCounts.GetValueOrDefault(r.Id), changes.GetValueOrDefault(r.Id))).ToList();

        var tracked = repos.Where(r => r.IsTracked).ToList();
        var scored = tracked.Where(r => r.LatestScore is not null).Select(r => r.LatestScore!.Value).ToList();
        int Count(HealthStatus s) => scored.Count(score => ScoreCalculator.StatusFor(score) == s);

        var summary = new AdminReposSummaryDto(
            Total: repos.Count,
            Tracked: tracked.Count,
            Public: tracked.Count(r => !r.IsPrivate && r.IsPublic),
            FriendsOnly: tracked.Count(r => !r.IsPrivate && !r.IsPublic && r.IsFriendVisible),
            Hidden: tracked.Count(r => !r.IsPrivate && !r.IsPublic && !r.IsFriendVisible),
            Private: tracked.Count(r => r.IsPrivate),
            AverageScore: scored.Count == 0 ? null : (int)Math.Round(scored.Average(), MidpointRounding.AwayFromZero),
            Passing: Count(HealthStatus.Passing),
            Warning: Count(HealthStatus.Warning),
            Critical: Count(HealthStatus.Critical),
            OpenIssues: dtos.Where(d => d.IsTracked).Sum(d => d.OpenIssues),
            LastScanAt: repos.Max(r => r.LastScannedAt));

        return new AdminReposResponse(summary, dtos);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<AdminRepoDetailDto>> Get(int id, CancellationToken ct)
    {
        var repo = await db.Repositories.FindAsync([id], ct);
        if (repo is null)
            return NotFound();

        var parts = await details.LoadAsync(id, HistoryLength, RecentlyClosedCount, ct);
        var changes = await ScoreChangesAsync(ct);

        return new AdminRepoDetailDto(
            ToDto(repo, parts.OpenIssues.Count, changes.GetValueOrDefault(id)),
            parts.Checks, parts.OpenIssues, parts.RecentlyClosed, parts.History);
    }

    // ---- visibility --------------------------------------------------------------------------------

    /// <summary>Changes who can see one repository, and whether it is scanned. Guests may see the change a few minutes late (their responses are cached).</summary>
    [HttpPut("{id:int}/visibility")]
    public async Task<ActionResult<VisibilityDto>> SetVisibility(int id, VisibilityChangeDto change, CancellationToken ct)
    {
        if (NothingToChange(change.Audience, change.IsTracked) is { } problem)
            return problem;

        var repo = await db.Repositories.FindAsync([id], ct);
        if (repo is null)
            return NotFound();

        if (CannotBeShared([repo], change.Audience) is { } refusal)
            return refusal;

        Apply(repo, change.Audience, change.IsTracked);
        await db.SaveChangesAsync(ct);

        return ToVisibility(repo);
    }

    /// <summary>The same change for several repositories. All or nothing: if any id is unknown, none is changed.</summary>
    [HttpPut("visibility")]
    public async Task<ActionResult<BulkVisibilityResult>> SetVisibilityInBulk(BulkVisibilityChangeDto change, CancellationToken ct)
    {
        if (NothingToChange(change.Audience, change.IsTracked) is { } problem)
            return problem;

        var ids = change.Ids.Distinct().ToList();
        var repos = await db.Repositories.Where(r => ids.Contains(r.Id)).ToListAsync(ct);

        var missing = ids.Except(repos.Select(r => r.Id)).ToList();
        if (missing.Count > 0)
            return Problem(
                title: "Unknown repositories",
                detail: $"No repository with id {string.Join(", ", missing)}. Nothing was changed.",
                statusCode: StatusCodes.Status404NotFound);

        if (CannotBeShared(repos, change.Audience) is { } refusal)
            return refusal;

        foreach (var repo in repos)
            Apply(repo, change.Audience, change.IsTracked);
        await db.SaveChangesAsync(ct);

        return new BulkVisibilityResult(repos.Count, repos.Select(ToVisibility).ToList());
    }

    private ActionResult? NothingToChange(Audience? audience, bool? isTracked) =>
        audience is null && isTracked is null
            ? Problem(title: "Nothing to change", detail: "Give an audience, isTracked, or both.", statusCode: StatusCodes.Status400BadRequest)
            : null;

    /// <summary>Refuses (400) to make any private repository public or friends-only. Nothing is changed.</summary>
    private ActionResult? CannotBeShared(IEnumerable<Repository> repos, Audience? audience)
    {
        if (audience is null or Audience.Hidden)
            return null;

        var privateNames = repos.Where(r => r.IsPrivate).Select(r => r.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return privateNames.Count == 0
            ? null
            : Problem(
                title: "Private repositories cannot be shared",
                detail: $"{string.Join(", ", privateNames)} {(privateNames.Count == 1 ? "is" : "are")} private on GitHub, so only you can see {(privateNames.Count == 1 ? "it" : "them")}. Nothing was changed.",
                statusCode: StatusCodes.Status400BadRequest);
    }

    private static void Apply(Repository repo, Audience? audience, bool? isTracked)
    {
        if (audience is { } a) repo.SetAudience(a);
        if (isTracked is { } t) repo.IsTracked = t;
    }

    private static VisibilityDto ToVisibility(Repository repo) => new(repo.Id, repo.IsTracked, repo.AudienceOf());

    /// <summary>Latest score minus the one before, per repository that has been scanned at least twice.</summary>
    private async Task<Dictionary<int, int?>> ScoreChangesAsync(CancellationToken ct)
    {
        var scores = await db.ScanResults
            .Select(s => new { s.RepositoryId, s.HealthScore, s.ScannedAt })
            .ToListAsync(ct);

        return scores.GroupBy(s => s.RepositoryId).ToDictionary(
            g => g.Key,
            g =>
            {
                var latestTwo = g.OrderByDescending(s => s.ScannedAt).Take(2).ToList();
                return latestTwo.Count == 2 ? latestTwo[0].HealthScore - latestTwo[1].HealthScore : (int?)null;
            });
    }

    private static AdminRepoDto ToDto(Repository r, int openIssues, int? change) => new(
        r.Id, r.Name, r.Description, r.Language, r.HtmlUrl,
        r.IsFork, r.IsArchived, r.IsPrivate, r.IsTracked, r.IsPublic, r.IsFriendVisible,
        r.LatestScore,
        r.LatestScore is null ? null : ScoreCalculator.StatusFor(r.LatestScore.Value),
        r.LastScannedAt, openIssues, change);
}

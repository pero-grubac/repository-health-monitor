using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>The scan-derived parts of a repository page: latest checks, issues and score history.</summary>
public record RepoDetailParts(
    IReadOnlyList<CheckDto> Checks,
    IReadOnlyList<IssueDto> OpenIssues,
    IReadOnlyList<IssueDto> RecentlyClosed,
    IReadOnlyList<ScorePointDto> History);

/// <summary>
/// Assembles what friends and the admin see on a repository page, so both are built the same way.
/// It does not decide who may look: callers check visibility first.
/// </summary>
public class RepositoryDetailService(AppDbContext db, IEnumerable<IChecker> checkers)
{
    public async Task<RepoDetailParts> LoadAsync(int repositoryId, int historyLength, int closedCount, CancellationToken ct = default)
    {
        var names = checkers.ToDictionary(c => c.Key, c => c.Name);
        string NameOf(string key) => names.GetValueOrDefault(key, key);

        // Only the latest scan's checks: they describe the repository as it is now.
        var latest = await db.ScanResults
            .Include(s => s.CheckResults)
            .Where(s => s.RepositoryId == repositoryId)
            .OrderByDescending(s => s.ScannedAt)
            .FirstOrDefaultAsync(ct);

        var checks = latest?.CheckResults
            .OrderBy(c => c.Id)
            .Select(c => new CheckDto(c.CheckerKey, NameOf(c.CheckerKey), c.Passed, c.Score, c.MaxScore, c.Severity, c.Message))
            .ToList() ?? [];

        var issues = await db.Issues.Where(i => i.RepositoryId == repositoryId).ToListAsync(ct);
        var scanned = await db.Repositories.Where(r => r.Id == repositoryId).Select(r => r.IsTracked).FirstOrDefaultAsync(ct);
        IssueDto ToIssue(Issue i) => new(i.Id, i.CheckerKey, NameOf(i.CheckerKey), i.Severity, i.Title, i.OpenedAt, i.ClosedAt);

        // Sorted here, not in SQL: severity is stored as text, so the database would order it alphabetically.
        // Ignored issues are out of the list, and so are those of a repository that is not scanned any more (kept, not closed).
        var open = issues.Where(i => i.ClosedAt is null && i.IgnoredAt is null && scanned)
            .OrderByDescending(i => i.Severity).ThenBy(i => i.OpenedAt).Select(ToIssue).ToList();
        var closed = issues.Where(i => i.ClosedAt is not null)
            .OrderByDescending(i => i.ClosedAt).Take(closedCount).Select(ToIssue).ToList();

        var history = await db.ScanResults
            .Where(s => s.RepositoryId == repositoryId)
            .OrderByDescending(s => s.ScannedAt)
            .Take(historyLength)
            .Select(s => new ScorePointDto(s.ScannedAt, s.HealthScore))
            .ToListAsync(ct);
        history.Reverse();

        return new RepoDetailParts(checks, open, closed, history);
    }
}

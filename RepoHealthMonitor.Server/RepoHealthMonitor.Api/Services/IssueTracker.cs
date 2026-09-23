using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>
/// Turns scan results into a tracked issue list: a failing check opens an issue, a passing (or no longer
/// evaluated) check closes it, and a check that keeps failing keeps its one open issue.
/// Closed issues are kept as history. Does not save; the caller saves together with the scan result.
/// </summary>
public class IssueTracker(AppDbContext db)
{
    public async Task ReconcileAsync(
        int repositoryId, IReadOnlyList<ScoredCheck> checks, DateTimeOffset now, CancellationToken ct = default)
    {
        // Keyed by checker + code, the same identity the database uses to keep one open issue.
        var failing = checks.Where(c => !c.Passed).ToDictionary(c => (c.CheckerKey, c.Code));

        var open = await db.Issues
            .Where(i => i.RepositoryId == repositoryId && i.ClosedAt == null)
            .ToListAsync(ct);

        foreach (var issue in open)
        {
            if (failing.Remove((issue.CheckerKey, issue.Code), out var check))
            {
                // Still failing: keep the issue, refresh wording and severity in case rules or details changed.
                issue.Title = check.Message;
                issue.Severity = check.Severity;
            }
            else
            {
                // Fixed, or the check was disabled or now fails differently.
                issue.ClosedAt = now;
            }
        }

        foreach (var check in failing.Values)
        {
            db.Issues.Add(new Issue
            {
                RepositoryId = repositoryId,
                CheckerKey = check.CheckerKey,
                Code = check.Code,
                Severity = check.Severity,
                Title = check.Message,
                OpenedAt = now,
            });
        }
    }
}

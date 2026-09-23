using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>Builds the weekly and monthly summaries from the scan and issue history.</summary>
public class ReportService(AppDbContext db, TimeProvider clock)
{
    private const int MoversShown = 5;

    public async Task<ReportDto> BuildAsync(ReportPeriod period, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();

        var repos = await db.Repositories.Where(r => r.IsTracked).ToListAsync(ct);

        var scansCompleted = await db.ScanRuns
            .CountAsync(r => r.Status == ScanStatus.Completed && r.StartedAt >= period.Start && r.StartedAt < period.End, ct);

        // Every score up to the end of the period, so both "at the end" and "at the start" can be read from it.
        var scans = (await db.ScanResults
                .Where(s => s.Repository.IsTracked && s.ScannedAt < period.End)
                .Select(s => new { s.RepositoryId, s.HealthScore, s.ScannedAt })
                .ToListAsync(ct))
            .GroupBy(s => s.RepositoryId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.ScannedAt).ToList());

        // Issues that opened, closed or were still open during the period. Anything closed before it began is left out.
        var issues = await db.Issues
            .Where(i => i.Repository.IsTracked && i.OpenedAt < period.End && (i.ClosedAt == null || i.ClosedAt >= period.Start))
            .Select(i => new { i.RepositoryId, i.Severity, i.OpenedAt, i.ClosedAt, i.IgnoredAt })
            .ToListAsync(ct);
        // Open at the end of the period, and not yet ignored then: ignoring an issue later does not rewrite what a past period looked like.
        var openAtEnd = issues.Where(i => (i.ClosedAt is null || i.ClosedAt >= period.End) && (i.IgnoredAt is null || i.IgnoredAt >= period.End)).ToList();

        var rows = repos.Select(repo =>
            {
                var history = scans.GetValueOrDefault(repo.Id) ?? [];
                var last = history.LastOrDefault();
                var before = history.LastOrDefault(s => s.ScannedAt < period.Start);
                var mine = openAtEnd.Where(i => i.RepositoryId == repo.Id).ToList();

                return new ReportRepoDto(
                    repo.Id, repo.Name, repo.AudienceOf(), repo.IsPrivate,
                    Score: last?.HealthScore,
                    PreviousScore: before?.HealthScore,
                    Change: last is not null && before is not null ? last.HealthScore - before.HealthScore : null,
                    Status: last is null ? null : ScoreCalculator.StatusFor(last.HealthScore),
                    OpenIssues: mine.Count,
                    CriticalIssues: mine.Count(i => i.Severity == Severity.Critical),
                    LastScannedAt: last?.ScannedAt);
            })
            .OrderByDescending(r => r.Score.HasValue).ThenByDescending(r => r.Score)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        static int? Average(IEnumerable<int?> scores)
        {
            var known = scores.OfType<int>().ToList();
            return known.Count == 0 ? null : (int)Math.Round(known.Average(), MidpointRounding.AwayFromZero);
        }

        var average = Average(rows.Select(r => r.Score));
        var previousAverage = Average(rows.Select(r => r.PreviousScore));

        int Count(HealthStatus status) => rows.Count(r => r.Status == status);

        var movers = rows
            .Where(r => r.Change is not (null or 0))
            .Select(r => new ReportMoverDto(r.Id, r.Name, r.Score!.Value, r.Change!.Value))
            .ToList();

        var next = period.Next;

        return new ReportDto(
            Period: new ReportPeriodDto(period.Kind, period.Start, period.End, IsComplete: now >= period.End),
            PreviousStart: DateOnly.FromDateTime(period.Previous.Start.UtcDateTime),
            NextStart: next.Start <= now ? DateOnly.FromDateTime(next.Start.UtcDateTime) : null,
            ScansCompleted: scansCompleted,
            AverageScore: average,
            PreviousAverageScore: previousAverage,
            AverageChange: average is not null && previousAverage is not null ? average - previousAverage : null,
            Issues: new ReportIssuesDto(
                Opened: issues.Count(i => i.OpenedAt >= period.Start),
                Closed: issues.Count(i => i.ClosedAt >= period.Start && i.ClosedAt < period.End),
                OpenAtEnd: openAtEnd.Count,
                CriticalAtEnd: openAtEnd.Count(i => i.Severity == Severity.Critical)),
            Distribution: new StatusDistributionDto(
                Count(HealthStatus.Passing), Count(HealthStatus.Warning), Count(HealthStatus.Critical),
                NotScanned: rows.Count(r => r.Status is null)),
            Improved: movers.Where(m => m.Change > 0).OrderByDescending(m => m.Change).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Take(MoversShown).ToList(),
            Declined: movers.Where(m => m.Change < 0).OrderBy(m => m.Change).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Take(MoversShown).ToList(),
            Repos: rows);
    }
}

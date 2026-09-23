using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Dtos;

/// <summary>The period a report covers. <paramref name="End"/> is exclusive.</summary>
public record ReportPeriodDto(ReportPeriodKind Kind, DateTimeOffset Start, DateTimeOffset End, bool IsComplete);

/// <summary>One repository's row: its score when the period ended, and when it began.</summary>
public record ReportRepoDto(
    int Id,
    string Name,
    Audience Audience,
    bool IsPrivate,
    int? Score,
    int? PreviousScore,
    int? Change,
    HealthStatus? Status,
    int OpenIssues,
    int CriticalIssues,
    DateTimeOffset? LastScannedAt);

public record ReportMoverDto(int RepositoryId, string Name, int Score, int Change);

public record ReportIssuesDto(int Opened, int Closed, int OpenAtEnd, int CriticalAtEnd);

/// <summary>
/// A summary of one period. Scores are the last scan before the period ended, compared with the last scan before
/// it began. Only repositories that are tracked today are included.
/// </summary>
public record ReportDto(
    ReportPeriodDto Period,
    DateOnly PreviousStart,
    DateOnly? NextStart,
    int ScansCompleted,
    int? AverageScore,
    int? PreviousAverageScore,
    int? AverageChange,
    ReportIssuesDto Issues,
    StatusDistributionDto Distribution,
    IReadOnlyList<ReportMoverDto> Improved,
    IReadOnlyList<ReportMoverDto> Declined,
    IReadOnlyList<ReportRepoDto> Repos);

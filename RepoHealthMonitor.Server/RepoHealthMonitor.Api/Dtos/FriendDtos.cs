using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Dtos;

// What a friend may see: everything a guest sees, plus the check breakdown, issues and history.
// Deliberately absent: visibility flags, GitHub ids, rules, passcodes and anything else administrative.

public record FriendRepoDto(
    int Id,
    string Name,
    string? Description,
    string? Language,
    string HtmlUrl,
    int? Score,
    HealthStatus? Status,
    DateTimeOffset? LastScannedAt,
    int OpenIssues);

public record FriendSummaryDto(
    int RepositoryCount,
    int? AverageScore,
    int Passing,
    int Warning,
    int Critical,
    int OpenIssues,
    DateTimeOffset? LastScanAt);

public record FriendReposResponse(FriendSummaryDto Summary, IReadOnlyList<FriendRepoDto> Repos);

/// <summary>One check from a repository's latest scan.</summary>
public record CheckDto(string Key, string Name, bool Passed, int Score, int MaxScore, Severity Severity, string Message);

public record IssueDto(
    int Id,
    string CheckKey,
    string CheckName,
    Severity Severity,
    string Title,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);

public record FriendRepoDetailDto(
    FriendRepoDto Repo,
    IReadOnlyList<CheckDto> Checks,
    IReadOnlyList<IssueDto> OpenIssues,
    IReadOnlyList<IssueDto> RecentlyClosed,
    IReadOnlyList<ScorePointDto> History);

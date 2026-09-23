using System.ComponentModel.DataAnnotations;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Dtos;

// The admin sees everything, including the flags that decide what guests and friends may see.

public record AdminRepoDto(
    int Id,
    string Name,
    string? Description,
    string? Language,
    string HtmlUrl,
    bool IsFork,
    bool IsArchived,
    /// <summary>Private on GitHub: visible to the admin only, and cannot be shared.</summary>
    bool IsPrivate,
    bool IsTracked,
    bool IsPublic,
    bool IsFriendVisible,
    int? Score,
    HealthStatus? Status,
    DateTimeOffset? LastScannedAt,
    int OpenIssues,
    /// <summary>Score now minus the score of the scan before, or null when there is no earlier scan.</summary>
    int? ScoreChange);

public record AdminReposSummaryDto(
    int Total,
    int Tracked,
    int Public,
    int FriendsOnly,
    /// <summary>Tracked and hidden by choice: public on GitHub, but the admin has not shared it.</summary>
    int Hidden,
    /// <summary>Tracked and private on GitHub. Always admin-only.</summary>
    int Private,
    int? AverageScore,
    int Passing,
    int Warning,
    int Critical,
    int OpenIssues,
    DateTimeOffset? LastScanAt);

public record AdminReposResponse(AdminReposSummaryDto Summary, IReadOnlyList<AdminRepoDto> Repos);

public record AdminRepoDetailDto(
    AdminRepoDto Repo,
    IReadOnlyList<CheckDto> Checks,
    IReadOnlyList<IssueDto> OpenIssues,
    IReadOnlyList<IssueDto> RecentlyClosed,
    IReadOnlyList<ScorePointDto> History);

// ---- scans ----------------------------------------------------------------------------------------

public record ScanRunDto(
    int Id,
    TriggerType Trigger,
    ScanStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    double? Seconds,
    int RepositoriesScanned,
    int RepositoriesFailed,
    string? ErrorMessage,
    /// <summary>Average score across the repositories of this run, or null when none were scanned.</summary>
    int? AverageScore,
    /// <summary>Average now minus the average of the run before, or null when either is missing.</summary>
    int? AverageChange);

public record ScanResultDto(
    int RepositoryId,
    string RepositoryName,
    int Score,
    HealthStatus Status,
    int? Change,
    int IssuesOpened,
    int IssuesClosed);

public record ScanRunDetailDto(ScanRunDto Run, IReadOnlyList<ScanResultDto> Results);

public record StartedScanDto(int RunId);

// ---- issues ---------------------------------------------------------------------------------------

/// <summary>Open = still failing and not ignored. Ignored = still failing but ignored. Closed = fixed.</summary>
public enum IssueState { Open, Closed, Ignored, All }

public record AdminIssueDto(
    int Id,
    int RepositoryId,
    string RepositoryName,
    string CheckKey,
    string CheckName,
    Severity Severity,
    string Title,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt,
    /// <summary>When the admin chose to ignore it. Ignored issues are out of every list and count until they are un-ignored.</summary>
    DateTimeOffset? IgnoredAt,
    /// <summary>The repository is scanned. Issues of one that is not are only listed when that repository is asked for.</summary>
    bool RepositoryTracked,
    /// <summary>The number of the issue created on GitHub from this one, if the admin created one.</summary>
    int? GitHubIssueNumber,
    string? GitHubIssueUrl,
    /// <summary>The app has a suggestion for this kind of problem. It says nothing about whether it fits this repository.</summary>
    bool FixAvailable,
    /// <summary>The number of the draft pull request opened from this issue's suggested fix, if any.</summary>
    int? PullRequestNumber,
    string? PullRequestUrl);

public record IssuesSummaryDto(int Open, int Critical, int Warning, int Info, int ClosedLast30Days, int Ignored);

/// <summary>Ignore an issue, or stop ignoring it. Required, so a request that forgets it cannot un-ignore by accident.</summary>
public record SetIgnoredDto
{
    [Required]
    public bool? Ignored { get; init; }
}

public record AdminIssuesResponse(
    IssuesSummaryDto Summary,
    IReadOnlyList<AdminIssueDto> Items,
    int Total,
    int Page,
    int PageSize,
    /// <summary>An issues token is set, so issues can be created on GitHub.</summary>
    bool CanCreateOnGitHub,
    /// <summary>A fixes token is set, so a suggested fix can be opened as a draft pull request.</summary>
    bool CanOpenPullRequests);

// ---- analytics ------------------------------------------------------------------------------------

public record TrendPointDto(int RunId, DateTimeOffset At, int AverageScore, int RepositoriesScanned);

public record MostImprovedDto(int RepositoryId, string Name, int Change);

public record StatusDistributionDto(int Passing, int Warning, int Critical, int NotScanned);

public record RepoScoreDto(int Id, string Name, int Score, HealthStatus Status);

public record AnalyticsDto(
    int Days,
    DateTimeOffset From,
    DateTimeOffset To,
    /// <summary>Average of the current scores of all tracked repositories.</summary>
    int? AverageScore,
    /// <summary>Last trend point minus the first one in the period, or null with fewer than two points.</summary>
    int? AverageScoreChange,
    int TotalScans,
    int IssuesOpened,
    int IssuesClosed,
    MostImprovedDto? MostImproved,
    IReadOnlyList<TrendPointDto> Trend,
    StatusDistributionDto Distribution,
    IReadOnlyList<RepoScoreDto> RepoScores);

// ---- checks ---------------------------------------------------------------------------------------

/// <summary>A check the scanner runs, with the weight and severity it has before any rules change them.</summary>
public record CheckInfoDto(string Key, string Name, int DefaultMaxScore, Severity DefaultSeverity);

// ---- creating an issue on GitHub -----------------------------------------------------------------

/// <summary>The text an issue would be posted with. Sent to the admin to look at, and sent back if they change it.</summary>
public record GitHubIssueDraftDto(string Title, string Body);

/// <summary>
/// What to post, when the admin has changed the text. Anything left out is the default. The title cannot be
/// blank (GitHub needs one); an empty body is allowed. The limits are GitHub's own.
/// </summary>
public record CreateGitHubIssueDto
{
    [StringLength(RepoHealthMonitor.Api.Services.GitHubIssueService.MaxTitleLength, MinimumLength = 1)]
    public string? Title { get; init; }

    [StringLength(RepoHealthMonitor.Api.Services.GitHubIssueService.MaxBodyLength)]
    public string? Body { get; init; }
}

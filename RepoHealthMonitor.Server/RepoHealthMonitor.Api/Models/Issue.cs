namespace RepoHealthMonitor.Api.Models;

/// <summary>
/// A tracked problem. Opened when a check first fails, closed when it passes again.
/// At most one open issue per (repository, checker, code), enforced by a partial unique index.
/// </summary>
public class Issue
{
    public int Id { get; set; }
    public int RepositoryId { get; set; }
    public Repository Repository { get; set; } = null!;

    public required string CheckerKey { get; set; }
    public required string Code { get; set; }
    public Severity Severity { get; set; }
    public required string Title { get; set; }
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>
    /// When the admin chose to ignore this issue. An ignored issue is still open underneath, so a rescan does not open
    /// a second one for the same problem, but it is left out of every list and count. It changes nothing about the score.
    /// </summary>
    public DateTimeOffset? IgnoredAt { get; set; }

    /// <summary>Set once the issue is mirrored to a real GitHub issue (post-MVP).</summary>
    public int? GitHubIssueNumber { get; set; }

    /// <summary>The number of the draft pull request opened on GitHub with a suggested fix for this issue, if any.</summary>
    public int? PullRequestNumber { get; set; }
}

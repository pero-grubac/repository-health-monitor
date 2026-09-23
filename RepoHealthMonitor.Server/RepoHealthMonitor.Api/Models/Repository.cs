namespace RepoHealthMonitor.Api.Models;

/// <summary>A GitHub repository tracked by the monitor. Public ones may be shown to others; private ones are for the admin alone.</summary>
public class Repository
{
    public int Id { get; set; }
    public long GitHubId { get; set; }
    public required string Name { get; set; }
    public required string FullName { get; set; }
    public string? Description { get; set; }
    public string? Language { get; set; }
    public required string HtmlUrl { get; set; }
    public bool IsFork { get; set; }
    public bool IsArchived { get; set; }

    /// <summary>
    /// Private on GitHub. Such a repository is visible to the admin only: it can never be public or friends-only
    /// (enforced when sharing, when reading, and by a database constraint), and its description is not stored.
    /// </summary>
    public bool IsPrivate { get; set; }

    /// <summary>Scanned at all. Forks and archived repos start untracked.</summary>
    public bool IsTracked { get; set; } = true;

    /// <summary>Guests can see it. Everything starts hidden until the admin opts in.</summary>
    public bool IsPublic { get; set; }

    /// <summary>Friends can see it even when <see cref="IsPublic"/> is false.</summary>
    public bool IsFriendVisible { get; set; }

    /// <summary>Denormalized from the latest scan so list views need no join.</summary>
    public int? LatestScore { get; set; }
    public DateTimeOffset? LastScannedAt { get; set; }

    public List<ScanResult> ScanResults { get; set; } = [];
}

using RepoHealthMonitor.Api.Checkers;

namespace RepoHealthMonitor.Api.GitHub;

/// <summary>A repository as listed by GitHub, before it is scanned.</summary>
public record GitHubRepoInfo(
    long Id,
    string Name,
    string FullName,
    string? Description,
    string? Language,
    string HtmlUrl,
    bool IsFork,
    bool IsArchived,
    bool IsPrivate,
    string DefaultBranch,
    string? LicenseSpdxId);

/// <summary>The only seam to GitHub. Everything else depends on this so it can be faked in tests.</summary>
public interface IGitHubClient
{
    /// <summary>The configured user's repositories: public ones, plus private ones when <c>GitHub:IncludePrivate</c> is on.</summary>
    Task<IReadOnlyList<GitHubRepoInfo>> GetRepositoriesAsync(CancellationToken ct = default);

    /// <summary>Fetches everything the checkers need for one repository.</summary>
    Task<RepositoryData> GetRepositoryDataAsync(GitHubRepoInfo repo, CancellationToken ct = default);
}

namespace RepoHealthMonitor.Api.Checkers;

/// <summary>
/// Everything the checkers need to know about a repository, fetched once per scan
/// (README, community profile and a recursive tree) to keep GitHub API usage low.
/// </summary>
public record RepositoryData
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? Language { get; init; }
    public string? ReadmeContent { get; init; }

    /// <summary>SPDX id detected by GitHub. Null when there is no license file, "NOASSERTION" when unrecognized.</summary>
    public string? LicenseSpdxId { get; init; }

    /// <summary>Content of the root .gitignore, null when it does not exist.</summary>
    public string? GitignoreContent { get; init; }

    /// <summary>All file paths in the default branch, relative to the repo root, using '/' separators.</summary>
    public IReadOnlyList<string> FilePaths { get; init; } = [];
    public DateTimeOffset? LastCommitAt { get; init; }
}

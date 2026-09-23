namespace RepoHealthMonitor.Api.GitHub;

/// <summary>An issue that now exists on GitHub.</summary>
public record CreatedGitHubIssue(int Number);

/// <summary>GitHub refused or could not create the issue. The message is safe to show to the admin.</summary>
public class GitHubIssueException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The only way the app writes to GitHub. Separate from <see cref="IGitHubClient"/>, which only reads, so the
/// scan can never write and the write token is used for nothing else.
/// </summary>
public interface IGitHubIssueWriter
{
    /// <summary>False when no issues token is set: creating issues is then switched off.</summary>
    bool IsConfigured { get; }

    /// <exception cref="GitHubIssueException">GitHub refused, or could not be reached.</exception>
    Task<CreatedGitHubIssue> CreateAsync(string repositoryName, string title, string body, CancellationToken ct = default);
}

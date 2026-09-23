namespace RepoHealthMonitor.Api.GitHub;

/// <summary>One file of a pull request, with the complete content it will have on the new branch.</summary>
public record PullRequestFile(string Path, string Content);

/// <summary>Everything needed to open a draft pull request from a fix.</summary>
public record DraftPullRequestRequest(
    string Repository,
    /// <summary>The wanted name of the new branch, under <see cref="FixBranch.Prefix"/>. A number is added if it is taken.</summary>
    string BranchName,
    string CommitMessage,
    string Title,
    string Body,
    IReadOnlyList<PullRequestFile> Files);

public record OpenedPullRequest(int Number, string Branch);

/// <summary>GitHub refused or could not be reached. The message is safe to show to the admin.</summary>
public class GitHubFixException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The branches the app creates. It never writes to any other.</summary>
public static class FixBranch
{
    public const string Prefix = "repohealth/";

    /// <summary>The wanted name, then the same with -2, -3 … added, for when a branch of that name already exists.</summary>
    public static IEnumerable<string> Candidates(string wanted)
    {
        if (!wanted.StartsWith(Prefix, StringComparison.Ordinal) || wanted.Length == Prefix.Length)
            throw new ArgumentException($"A fix branch must be named {Prefix}something.", nameof(wanted));

        yield return wanted;
        for (var n = 2; n <= 20; n++)
            yield return $"{wanted}-{n}";
    }
}

/// <summary>
/// The only way the app changes a repository, and it can do exactly one thing: put a commit on a NEW branch and
/// open a DRAFT pull request from it. There is deliberately no method to merge, to update an existing branch or
/// to close anything, so no code path can do those. A draft cannot be merged on GitHub until its owner marks it
/// ready for review, which is a second barrier that GitHub itself enforces.
/// </summary>
public interface IGitHubFixWriter
{
    /// <summary>False when no fixes token is set: opening pull requests is then switched off.</summary>
    bool IsConfigured { get; }

    /// <exception cref="GitHubFixException">GitHub refused, or could not be reached. No pull request was opened.</exception>
    Task<OpenedPullRequest> OpenDraftAsync(DraftPullRequestRequest request, CancellationToken ct = default);
}

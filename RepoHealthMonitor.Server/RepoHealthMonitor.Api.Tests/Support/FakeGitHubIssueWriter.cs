using RepoHealthMonitor.Api.GitHub;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>Stands in for GitHub's issue creation: records what was asked for, or fails on request.</summary>
public sealed class FakeGitHubIssueWriter : IGitHubIssueWriter
{
    private readonly object _lock = new();
    private int _next = 100;

    public bool IsConfigured { get; set; } = true;

    /// <summary>Everything that was "created", in order.</summary>
    public List<(string Repository, string Title, string Body)> Created { get; } = [];

    /// <summary>When set, the next calls throw it, like GitHub refusing.</summary>
    public GitHubIssueException? Failure { get; set; }

    /// <summary>When set, creation waits for it, which holds a request "in flight" to test double clicks.</summary>
    public TaskCompletionSource? Blocker { get; set; }

    public async Task<CreatedGitHubIssue> CreateAsync(string repositoryName, string title, string body, CancellationToken ct = default)
    {
        if (Blocker is not null)
            await Blocker.Task.WaitAsync(ct);
        if (Failure is not null)
            throw Failure;

        lock (_lock)
            Created.Add((repositoryName, title, body));

        return new CreatedGitHubIssue(Interlocked.Increment(ref _next));
    }
}

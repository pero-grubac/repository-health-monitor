using RepoHealthMonitor.Api.GitHub;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>Stands in for GitHub's pull request creation: records what was asked for, or fails on request.</summary>
public sealed class FakeGitHubFixWriter : IGitHubFixWriter
{
    private readonly object _lock = new();
    private int _next = 200;

    public bool IsConfigured { get; set; } = true;

    /// <summary>Every pull request that was "opened", in order.</summary>
    public List<DraftPullRequestRequest> Opened { get; } = [];

    /// <summary>When set, calls throw it, like GitHub refusing.</summary>
    public GitHubFixException? Failure { get; set; }

    /// <summary>When set, opening waits for it, which holds a request "in flight" to test double clicks.</summary>
    public TaskCompletionSource? Blocker { get; set; }

    public async Task<OpenedPullRequest> OpenDraftAsync(DraftPullRequestRequest request, CancellationToken ct = default)
    {
        if (Blocker is not null)
            await Blocker.Task.WaitAsync(ct);
        if (Failure is not null)
            throw Failure;

        lock (_lock)
            Opened.Add(request);

        return new OpenedPullRequest(Interlocked.Increment(ref _next), request.BranchName);
    }
}

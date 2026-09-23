using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.GitHub;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>Scriptable stand-in for GitHub: list repos, hand back canned data, or fail for chosen repos.</summary>
public sealed class FakeGitHubClient : IGitHubClient
{
    public List<GitHubRepoInfo> Repos { get; } = [];
    public Dictionary<string, RepositoryData> Data { get; } = [];
    public HashSet<string> FailingRepos { get; } = [];

    /// <summary>Makes the repository list call fail, like a GitHub outage or an exhausted rate limit.</summary>
    public bool ListFails { get; set; }

    /// <summary>When set, the repository list call waits for it, which holds a scan "in progress".</summary>
    public TaskCompletionSource? Blocker { get; set; }

    public static GitHubRepoInfo Info(long id, string name, bool fork = false, bool archived = false,
        string? description = "desc", bool isPrivate = false) =>
        new(id, name, $"pero-grubac/{name}", description, "C#", $"https://github.com/pero-grubac/{name}",
            fork, archived, isPrivate, "main", "MIT");

    /// <summary>Registers a repository together with the data a scan will see for it.</summary>
    public void Add(long id, string name, RepositoryData data, bool fork = false, bool archived = false, bool isPrivate = false)
    {
        Repos.Add(Info(id, name, fork, archived, isPrivate: isPrivate));
        Data[name] = data;
    }

    public async Task<IReadOnlyList<GitHubRepoInfo>> GetRepositoriesAsync(CancellationToken ct = default)
    {
        if (Blocker is not null)
            await Blocker.Task.WaitAsync(ct);
        if (ListFails)
            throw new HttpRequestException("GitHub is down");
        return Repos.ToList();
    }

    public Task<RepositoryData> GetRepositoryDataAsync(GitHubRepoInfo repo, CancellationToken ct = default)
    {
        if (FailingRepos.Contains(repo.Name))
            throw new HttpRequestException($"boom for {repo.Name}");
        return Task.FromResult(Data[repo.Name]);
    }
}

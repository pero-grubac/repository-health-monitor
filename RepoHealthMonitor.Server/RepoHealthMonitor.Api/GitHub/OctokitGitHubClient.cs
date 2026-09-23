using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Octokit;
using RepoHealthMonitor.Api.Checkers;

namespace RepoHealthMonitor.Api.GitHub;

public class OctokitGitHubClient : IGitHubClient
{
    private readonly Octokit.GitHubClient _client;
    private readonly string _username;
    private readonly bool _includePrivate;

    public OctokitGitHubClient(IOptions<GitHubOptions> options)
    {
        _username = options.Value.Username;
        _includePrivate = options.Value.IncludePrivate;
        _client = new Octokit.GitHubClient(new ProductHeaderValue("RepoHealthMonitor"));
        if (!string.IsNullOrWhiteSpace(options.Value.Token))
            _client.Credentials = new Credentials(options.Value.Token);
    }

    public async Task<IReadOnlyList<GitHubRepoInfo>> GetRepositoriesAsync(CancellationToken ct = default)
    {
        var repos = _includePrivate ? await GetOwnedRepositoriesAsync() : await GetPublicRepositoriesAsync();

        return repos
            .Select(r => new GitHubRepoInfo(
                r.Id, r.Name, r.FullName, r.Description, r.Language, r.HtmlUrl,
                r.Fork, r.Archived, r.Private, r.DefaultBranch, r.License?.SpdxId))
            .ToList();
    }

    private async Task<IReadOnlyList<Repository>> GetPublicRepositoriesAsync() =>
        (await _client.Repository.GetAllForUser(_username, new ApiOptions { PageSize = 100 }))
        .Where(r => !r.Private)
        .ToList();

    /// <summary>
    /// Everything the token's owner owns, private included. Repositories owned by others (collaborations,
    /// organisations) are left out, so the monitor's scope stays "this user's repositories".
    /// </summary>
    private async Task<IReadOnlyList<Repository>> GetOwnedRepositoriesAsync() =>
        (await _client.Repository.GetAllForCurrent(
            new RepositoryRequest { Affiliation = RepositoryAffiliation.Owner, Visibility = RepositoryRequestVisibility.All },
            new ApiOptions { PageSize = 100 }))
        .Where(r => string.Equals(r.Owner.Login, _username, StringComparison.OrdinalIgnoreCase))
        .ToList();

    public async Task<RepositoryData> GetRepositoryDataAsync(GitHubRepoInfo repo, CancellationToken ct = default)
    {
        var owner = _username;

        // Independent of each other, so fetch together.
        var readmeTask = GetReadmeAsync(owner, repo.Name);
        var treeTask = GetFilePathsAsync(owner, repo);
        var commitTask = GetLastCommitAsync(owner, repo);
        await Task.WhenAll(readmeTask, treeTask, commitTask);

        var paths = treeTask.Result;
        var gitignore = paths.Contains(".gitignore") ? await GetTextAsync(owner, repo.Name, ".gitignore") : null;

        return new RepositoryData
        {
            Name = repo.Name,
            Description = repo.Description,
            Language = repo.Language,
            LicenseSpdxId = repo.LicenseSpdxId,
            ReadmeContent = readmeTask.Result,
            GitignoreContent = gitignore,
            FilePaths = paths,
            LastCommitAt = commitTask.Result,
        };
    }

    private async Task<string?> GetReadmeAsync(string owner, string name)
    {
        try
        {
            return (await _client.Repository.Content.GetReadme(owner, name)).Content;
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    private async Task<string?> GetTextAsync(string owner, string name, string path)
    {
        try
        {
            return Encoding.UTF8.GetString(await _client.Repository.Content.GetRawContent(owner, name, path));
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<string>> GetFilePathsAsync(string owner, GitHubRepoInfo repo)
    {
        try
        {
            // A truncated tree (very large repo) still holds enough paths for the checkers.
            var tree = await _client.Git.Tree.GetRecursive(owner, repo.Name, repo.DefaultBranch);
            return tree.Tree.Where(i => i.Type == TreeType.Blob).Select(i => i.Path).ToList();
        }
        catch (Exception ex) when (IsEmptyRepository(ex))
        {
            return [];
        }
    }

    private async Task<DateTimeOffset?> GetLastCommitAsync(string owner, GitHubRepoInfo repo)
    {
        try
        {
            var commits = await _client.Repository.Commit.GetAll(
                owner, repo.Name,
                new CommitRequest { Sha = repo.DefaultBranch },
                new ApiOptions { PageSize = 1, PageCount = 1 });

            return commits.FirstOrDefault()?.Commit.Committer.Date;
        }
        catch (Exception ex) when (IsEmptyRepository(ex))
        {
            return null;
        }
    }

    /// <summary>GitHub answers 409 (or 404 for a missing branch) for repositories without any commit.</summary>
    private static bool IsEmptyRepository(Exception ex) =>
        ex is NotFoundException || ex is ApiException { StatusCode: HttpStatusCode.Conflict };
}

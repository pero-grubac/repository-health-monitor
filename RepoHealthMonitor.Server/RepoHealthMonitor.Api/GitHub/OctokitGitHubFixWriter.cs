using Microsoft.Extensions.Options;
using Octokit;

namespace RepoHealthMonitor.Api.GitHub;

public class OctokitGitHubFixWriter : IGitHubFixWriter
{
    private readonly Octokit.IGitHubClient? _client;
    private readonly string _owner;

    public OctokitGitHubFixWriter(IOptions<GitHubOptions> options)
    {
        _owner = options.Value.Username;

        if (!string.IsNullOrWhiteSpace(options.Value.FixesToken))
        {
            _client = new Octokit.GitHubClient(new ProductHeaderValue("RepoHealthMonitor"))
            {
                Credentials = new Credentials(options.Value.FixesToken),
            };
        }
    }

    /// <summary>For tests, which give it a client that talks to a script instead of GitHub.</summary>
    public OctokitGitHubFixWriter(Octokit.IGitHubClient client, string owner)
    {
        _client = client;
        _owner = owner;
    }

    public bool IsConfigured => _client is not null;

    public async Task<OpenedPullRequest> OpenDraftAsync(DraftPullRequestRequest request, CancellationToken ct = default)
    {
        if (_client is null)
            throw new GitHubFixException("Opening pull requests is not set up.");

        // Refuse anything that could reach outside the repository's working tree, before any call is made.
        foreach (var file in request.Files)
        {
            if (string.IsNullOrWhiteSpace(file.Path) || file.Path.StartsWith('/') || file.Path.Split('/').Any(part => part is ".." or "." or ""))
                throw new GitHubFixException($"\"{file.Path}\" is not a valid path in a repository.");

            // Workflow files run with the repository's secrets. The app never writes one, whoever asks.
            if (Fixes.FixFile.IsProtectedPath(file.Path))
                throw new GitHubFixException($"\"{file.Path}\" is under .github/, which this app never writes to. Add that file yourself.");
        }
        if (request.Files.Count == 0)
            throw new GitHubFixException("There are no files to put in the pull request.");

        // Fails on a bad branch name before touching GitHub.
        var candidates = FixBranch.Candidates(request.BranchName).ToList();

        try
        {
            var repository = await _client.Repository.Get(_owner, request.Repository);
            var baseBranch = repository.DefaultBranch;

            var baseRef = await _client.Git.Reference.Get(_owner, request.Repository, $"heads/{baseBranch}");
            var baseCommit = await _client.Git.Commit.Get(_owner, request.Repository, baseRef.Object.Sha);

            var tree = new NewTree { BaseTree = baseCommit.Tree.Sha };
            foreach (var file in request.Files)
            {
                var blob = await _client.Git.Blob.Create(_owner, request.Repository, new NewBlob { Content = file.Content, Encoding = EncodingType.Utf8 });
                tree.Tree.Add(new NewTreeItem { Path = file.Path, Mode = "100644", Type = TreeType.Blob, Sha = blob.Sha });
            }
            var newTree = await _client.Git.Tree.Create(_owner, request.Repository, tree);
            var commit = await _client.Git.Commit.Create(_owner, request.Repository, new NewCommit(request.CommitMessage, newTree.Sha, baseRef.Object.Sha));

            // A brand-new branch under the fix prefix. Creating a reference that exists is refused by GitHub (422),
            // so nothing already there can be overwritten; the next free name is tried instead.
            string? branch = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    await _client.Git.Reference.Create(_owner, request.Repository, new NewReference($"refs/heads/{candidate}", commit.Sha));
                    branch = candidate;
                    break;
                }
                catch (ApiValidationException)
                {
                    // That name is taken.
                }
            }
            if (branch is null)
                throw new GitHubFixException("Every branch name the app would use is already taken. Delete some old repohealth/ branches on GitHub and try again.");

            try
            {
                var pull = await _client.PullRequest.Create(_owner, request.Repository,
                    new NewPullRequest(request.Title, branch, baseBranch) { Body = request.Body, Draft = true });
                return new OpenedPullRequest(pull.Number, branch);
            }
            catch
            {
                await TryDeleteBranchAsync(request.Repository, branch);
                throw;
            }
        }
        catch (GitHubFixException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubFixException(Explain(ex, request.Repository), ex);
        }
    }

    /// <summary>Takes back the branch this call just made, so a failed attempt leaves nothing behind. Best effort.</summary>
    private async Task TryDeleteBranchAsync(string repository, string branch)
    {
        // Only ever a branch created a moment ago in this same call, and only under the fix prefix.
        if (!branch.StartsWith(FixBranch.Prefix, StringComparison.Ordinal))
            return;

        try
        {
            await _client!.Git.Reference.Delete(_owner, repository, $"heads/{branch}");
        }
        catch (Exception)
        {
            // Leaving an unused branch behind is harmless.
        }
    }

    /// <summary>What went wrong, in words the admin can act on. Never includes the token or the raw response.</summary>
    private static string Explain(Exception ex, string repository) => ex switch
    {
        NotFoundException or AuthorizationException =>
            $"GitHub would not let the fixes token open a pull request in {repository}. Give the token Contents and Pull requests read and write on that repository.",
        RateLimitExceededException or AbuseException =>
            "GitHub is limiting requests right now. Wait a minute and try again.",
        ApiValidationException =>
            $"GitHub rejected the pull request for {repository}. It may have no commits yet, or pull requests may be turned off.",
        _ => "Could not reach GitHub. Try again in a moment.",
    };
}

using System.Net;
using Microsoft.Extensions.Options;
using Octokit;

namespace RepoHealthMonitor.Api.GitHub;

public class OctokitGitHubIssueWriter : IGitHubIssueWriter
{
    private readonly Octokit.GitHubClient? _client;
    private readonly string _owner;

    public OctokitGitHubIssueWriter(IOptions<GitHubOptions> options)
    {
        _owner = options.Value.Username;

        if (!string.IsNullOrWhiteSpace(options.Value.IssuesToken))
        {
            _client = new Octokit.GitHubClient(new ProductHeaderValue("RepoHealthMonitor"))
            {
                Credentials = new Credentials(options.Value.IssuesToken),
            };
        }
    }

    public bool IsConfigured => _client is not null;

    public async Task<CreatedGitHubIssue> CreateAsync(string repositoryName, string title, string body, CancellationToken ct = default)
    {
        if (_client is null)
            throw new GitHubIssueException("Creating GitHub issues is not set up.");

        try
        {
            var created = await _client.Issue.Create(_owner, repositoryName, new NewIssue(title) { Body = body });
            return new CreatedGitHubIssue(created.Number);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new GitHubIssueException(Explain(ex, repositoryName), ex);
        }
    }

    /// <summary>What went wrong, in words the admin can act on. Never includes the token or the raw response.</summary>
    private static string Explain(Exception ex, string repository) => ex switch
    {
        // GitHub answers 404 for a repository the token cannot see, so both mean "check the token's access".
        NotFoundException or AuthorizationException =>
            $"GitHub would not let the issues token create an issue in {repository}. Give the token Issues: read and write on that repository.",
        RateLimitExceededException or AbuseException =>
            "GitHub is limiting requests right now. Wait a minute and try again.",
        ApiValidationException =>
            $"GitHub rejected the issue. Issues may be turned off on {repository}.",
        ApiException { StatusCode: HttpStatusCode.Gone } =>
            $"Issues are turned off on {repository}.",
        _ => "Could not reach GitHub. Try again in a moment.",
    };
}

using System.Text.RegularExpressions;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

public partial class CiCdChecker : IChecker
{
    private static readonly (Regex Pattern, string Provider)[] Providers =
    [
        (GitHubActionsRegex(), "GitHub Actions"),
        (new Regex(@"^\.gitlab-ci\.ya?ml$", RegexOptions.IgnoreCase), "GitLab CI"),
        (new Regex(@"^Jenkinsfile$", RegexOptions.IgnoreCase), "Jenkins"),
        (new Regex(@"^\.circleci/config\.ya?ml$", RegexOptions.IgnoreCase), "CircleCI"),
        (new Regex(@"^azure-pipelines\.ya?ml$", RegexOptions.IgnoreCase), "Azure Pipelines"),
        (new Regex(@"^\.travis\.ya?ml$", RegexOptions.IgnoreCase), "Travis CI"),
        (new Regex(@"^bitbucket-pipelines\.ya?ml$", RegexOptions.IgnoreCase), "Bitbucket Pipelines"),
    ];

    public string Key => "cicd";
    public string Name => "CI/CD";
    public CheckDefaults Defaults => new(15, Severity.Warning);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules)
    {
        foreach (var (pattern, provider) in Providers)
        {
            if (repo.FilePaths.Any(p => pattern.IsMatch(p)))
                return new CheckOutcome(1, "cicd.ok", $"CI/CD configured with {provider}");
        }
        return new CheckOutcome(0, "cicd.missing", "No CI/CD configuration found");
    }

    [GeneratedRegex(@"^\.github/workflows/[^/]+\.ya?ml$", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubActionsRegex();
}

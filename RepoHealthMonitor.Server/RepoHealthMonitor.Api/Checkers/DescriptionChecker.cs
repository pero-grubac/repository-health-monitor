using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

public class DescriptionChecker : IChecker
{
    public string Key => "description";
    public string Name => "Description";
    public CheckDefaults Defaults => new(5, Severity.Info);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules) =>
        string.IsNullOrWhiteSpace(repo.Description)
            ? new CheckOutcome(0, "description.missing", "Repository has no description on GitHub")
            : new CheckOutcome(1, "description.ok", "Repository description is set");
}

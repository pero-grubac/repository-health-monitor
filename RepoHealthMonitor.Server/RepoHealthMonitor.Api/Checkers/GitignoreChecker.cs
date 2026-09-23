using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

public class GitignoreChecker : IChecker
{
    /// <summary>Fewer effective patterns than this is treated as a placeholder file.</summary>
    private const int MinPatterns = 3;

    public string Key => "gitignore";
    public string Name => ".gitignore";
    public CheckDefaults Defaults => new(10, Severity.Warning);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules)
    {
        var inTree = repo.FilePaths.Any(p => p.Equals(".gitignore", StringComparison.OrdinalIgnoreCase));
        if (repo.GitignoreContent is null && !inTree)
            return new CheckOutcome(0, "gitignore.missing", "No .gitignore file found");

        // The file exists but its content was not fetched: give it the benefit of the doubt.
        if (repo.GitignoreContent is null)
            return new CheckOutcome(1, "gitignore.ok", ".gitignore file exists");

        var patterns = repo.GitignoreContent
            .Split('\n')
            .Select(l => l.Trim())
            .Count(l => l.Length > 0 && l[0] != '#');

        return patterns >= MinPatterns
            ? new CheckOutcome(1, "gitignore.ok", ".gitignore file exists")
            : new CheckOutcome(0.5, "gitignore.minimal",
                $".gitignore has only {patterns} pattern(s), at least {MinPatterns} expected");
    }
}

using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

/// <summary>Flags repositories without a recent commit. Takes a clock so tests are deterministic.</summary>
public class ActivityChecker(TimeProvider clock) : IChecker
{
    public string Key => "activity";
    public string Name => "Activity";
    public CheckDefaults Defaults => new(10, Severity.Info);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules)
    {
        if (repo.LastCommitAt is null)
            return new CheckOutcome(0, "activity.unknown", "No commits found");

        var days = (clock.GetUtcNow() - repo.LastCommitAt.Value).TotalDays;

        // Within the limit: active. Up to twice the limit: stale, half credit. Beyond that: inactive.
        if (days <= rules.InactiveAfterDays)
            return new CheckOutcome(1, "activity.ok", $"Last commit {(int)days} day(s) ago");
        if (days <= rules.InactiveAfterDays * 2)
            return new CheckOutcome(0.5, "activity.stale",
                $"No commits for {(int)days} days, limit is {rules.InactiveAfterDays}");
        return new CheckOutcome(0, "activity.inactive", $"No commits for {(int)days} days, repository looks abandoned");
    }
}

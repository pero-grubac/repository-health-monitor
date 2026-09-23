using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

/// <summary>Weight and severity used unless the active <see cref="RuleConfig"/> overrides them.</summary>
public record CheckDefaults(int MaxScore, Severity Severity);

/// <summary>
/// What a checker found. <see cref="Ratio"/> is 0..1 and gets scaled by the check's weight,
/// so checkers never need to know how much they are worth.
/// </summary>
public record CheckOutcome(double Ratio, string Code, string Message)
{
    public bool Passed => Ratio >= 1.0;
}

/// <summary>
/// A single quality check. Checkers are pure functions over already-fetched
/// <see cref="RepositoryData"/>: no I/O, so they are trivial to unit test and to run in parallel.
/// Adding a checker = one new class + one DI registration.
/// </summary>
public interface IChecker
{
    /// <summary>Stable identifier used in rules, results and issues, e.g. <c>readme</c>.</summary>
    string Key { get; }
    string Name { get; }
    CheckDefaults Defaults { get; }
    CheckOutcome Check(RepositoryData repo, RuleConfig rules);
}

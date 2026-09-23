using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>A checker outcome after rules were applied: weight, severity and integer score.</summary>
public record ScoredCheck(
    string CheckerKey, string Code, bool Passed, int Score, int MaxScore, Severity Severity, string Message);

public class ScoreCalculator
{
    public const int PassingThreshold = 70;
    public const int WarningThreshold = 50;

    /// <summary>Runs every enabled checker and applies the rule overrides for weight and severity.</summary>
    public IReadOnlyList<ScoredCheck> Evaluate(IEnumerable<IChecker> checkers, RepositoryData repo, RuleConfig rules)
    {
        var scored = new List<ScoredCheck>();
        foreach (var checker in checkers)
        {
            var setting = rules.SettingFor(checker.Key);
            if (!setting.Enabled) continue;

            var maxScore = setting.MaxScore ?? checker.Defaults.MaxScore;
            var severity = setting.Severity ?? checker.Defaults.Severity;
            var outcome = checker.Check(repo, rules);
            var score = (int)Math.Round(Math.Clamp(outcome.Ratio, 0, 1) * maxScore, MidpointRounding.AwayFromZero);

            scored.Add(new ScoredCheck(checker.Key, outcome.Code, outcome.Passed, score, maxScore, severity, outcome.Message));
        }
        return scored;
    }

    /// <summary>Sum of scores over sum of weights, as a 0..100 integer.</summary>
    public int Calculate(IEnumerable<ScoredCheck> checks)
    {
        var list = checks.ToList();
        var max = list.Sum(c => c.MaxScore);
        return max == 0 ? 0 : (int)Math.Round(100.0 * list.Sum(c => c.Score) / max, MidpointRounding.AwayFromZero);
    }

    public static HealthStatus StatusFor(int score) => score switch
    {
        >= PassingThreshold => HealthStatus.Passing,
        >= WarningThreshold => HealthStatus.Warning,
        _ => HealthStatus.Critical,
    };
}

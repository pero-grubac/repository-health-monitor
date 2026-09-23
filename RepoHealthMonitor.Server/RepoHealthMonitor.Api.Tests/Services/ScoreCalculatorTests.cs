using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Tests.Services;

public class ScoreCalculatorTests
{
    private readonly ScoreCalculator _calculator = new();
    private readonly RepositoryData _repo = new() { Name = "demo" };

    private sealed class FakeChecker(string key, int maxScore, double ratio, Severity severity = Severity.Warning) : IChecker
    {
        public string Key => key;
        public string Name => key;
        public CheckDefaults Defaults => new(maxScore, severity);
        public CheckOutcome Check(RepositoryData repo, RuleConfig rules) => new(ratio, $"{key}.code", key);
    }

    [Fact]
    public void AllChecksPassing_ScoresHundred()
    {
        var checks = _calculator.Evaluate([new FakeChecker("a", 25, 1), new FakeChecker("b", 15, 1)], _repo, new RuleConfig());

        Assert.Equal(100, _calculator.Calculate(checks));
    }

    [Fact]
    public void Score_IsWeightedByMaxScore()
    {
        // 25 of 25 and 0 of 15 -> 25 / 40 = 62.5 -> 63
        var checks = _calculator.Evaluate([new FakeChecker("a", 25, 1), new FakeChecker("b", 15, 0)], _repo, new RuleConfig());

        Assert.Equal(63, _calculator.Calculate(checks));
    }

    [Fact]
    public void DisabledChecks_AreSkippedAndDoNotAffectTheScore()
    {
        var rules = new RuleConfig { Checks = { ["b"] = new CheckSetting { Enabled = false } } };

        var checks = _calculator.Evaluate([new FakeChecker("a", 25, 1), new FakeChecker("b", 15, 0)], _repo, rules);

        Assert.Single(checks);
        Assert.Equal(100, _calculator.Calculate(checks));
    }

    [Fact]
    public void RuleOverrides_ChangeWeightAndSeverity()
    {
        var rules = new RuleConfig { Checks = { ["a"] = new CheckSetting { MaxScore = 50, Severity = Severity.Critical } } };

        var check = _calculator.Evaluate([new FakeChecker("a", 25, 0.5)], _repo, rules).Single();

        Assert.Equal(50, check.MaxScore);
        Assert.Equal(25, check.Score);
        Assert.Equal(Severity.Critical, check.Severity);
    }

    [Fact]
    public void NoChecks_ScoresZeroInsteadOfDividingByZero()
    {
        Assert.Equal(0, _calculator.Calculate([]));
    }

    [Theory]
    [InlineData(100, HealthStatus.Passing)]
    [InlineData(70, HealthStatus.Passing)]
    [InlineData(69, HealthStatus.Warning)]
    [InlineData(50, HealthStatus.Warning)]
    [InlineData(49, HealthStatus.Critical)]
    [InlineData(0, HealthStatus.Critical)]
    public void StatusThresholds(int score, HealthStatus expected)
    {
        Assert.Equal(expected, ScoreCalculator.StatusFor(score));
    }
}

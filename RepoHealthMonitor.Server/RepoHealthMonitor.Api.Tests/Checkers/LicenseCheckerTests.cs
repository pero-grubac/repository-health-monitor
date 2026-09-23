using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Tests.Checkers;

public class LicenseCheckerTests
{
    private readonly LicenseChecker _checker = new();

    private CheckOutcome Run(string? spdx) =>
        _checker.Check(new RepositoryData { Name = "demo", LicenseSpdxId = spdx }, new RuleConfig());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoLicense_ScoresZero(string? spdx)
    {
        var outcome = Run(spdx);

        Assert.Equal("license.missing", outcome.Code);
        Assert.Equal(0, outcome.Ratio);
    }

    [Theory]
    [InlineData("NOASSERTION")]
    [InlineData("OTHER")]
    public void UnrecognizedLicense_GetsPartialCredit(string spdx)
    {
        var outcome = Run(spdx);

        Assert.Equal("license.unrecognized", outcome.Code);
        Assert.Equal(0.5, outcome.Ratio);
        Assert.False(outcome.Passed);
    }

    [Fact]
    public void RecognizedLicense_Passes()
    {
        var outcome = Run("MIT");

        Assert.True(outcome.Passed);
        Assert.Contains("MIT", outcome.Message);
    }
}

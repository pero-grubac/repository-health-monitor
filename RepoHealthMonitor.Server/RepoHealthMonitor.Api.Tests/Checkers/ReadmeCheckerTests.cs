using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Tests.Checkers;

public class ReadmeCheckerTests
{
    private readonly ReadmeChecker _checker = new();
    private readonly RuleConfig _rules = new() { MinReadmeLength = 200 };

    private static RepositoryData Repo(string? readme) => new() { Name = "demo", ReadmeContent = readme };

    private static string Padding(int length) => new('x', length);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    public void MissingReadme_ScoresZero(string? readme)
    {
        var outcome = _checker.Check(Repo(readme), _rules);

        Assert.Equal("readme.missing", outcome.Code);
        Assert.Equal(0, outcome.Ratio);
        Assert.False(outcome.Passed);
    }

    [Fact]
    public void ShortReadme_IsFlaggedAsTooShort()
    {
        var outcome = _checker.Check(Repo("# Demo\nTiny."), _rules);

        Assert.Equal("readme.too_short", outcome.Code);
        Assert.InRange(outcome.Ratio, 0.01, 0.99);
    }

    [Fact]
    public void LongReadmeWithoutSections_ListsMissingSections()
    {
        var outcome = _checker.Check(Repo("# Demo\n" + Padding(300)), _rules);

        Assert.Equal("readme.missing_sections", outcome.Code);
        Assert.Contains("installation", outcome.Message);
        Assert.Contains("usage", outcome.Message);
        Assert.DoesNotContain("license", outcome.Message);
    }

    [Fact]
    public void ByDefault_ALicenseSectionIsNotRequired()
    {
        var readme = "# Demo\n" + Padding(200) + "\n## Installation\nx\n## Usage\nx\n";

        Assert.True(_checker.Check(Repo(readme), new RuleConfig()).Passed);
    }

    [Fact]
    public void ALicenseSection_CanStillBeRequiredByRules()
    {
        var rules = new RuleConfig { MinReadmeLength = 10, RequiredReadmeSections = ["license"] };

        var outcome = _checker.Check(Repo("# Demo\nhello world!!\n## Usage\nx"), rules);

        Assert.Equal("readme.missing_sections", outcome.Code);
    }

    [Fact]
    public void CompleteReadme_Passes()
    {
        var readme = "# Demo\n" + Padding(200) + "\n## Installation\nrun it\n## Usage\nuse it\n## License\nMIT\n";

        var outcome = _checker.Check(Repo(readme), _rules);

        Assert.Equal("readme.ok", outcome.Code);
        Assert.True(outcome.Passed);
    }

    [Fact]
    public void IntroParagraph_CountsAsDescription()
    {
        var readme = "# Demo\n\nA small tool that scans repositories and scores their health.\n" + Padding(200) +
                     "\n## Install\nx\n## Usage\nx\n## License\nx\n";

        Assert.True(_checker.Check(Repo(readme), _rules).Passed);
    }

    [Fact]
    public void SectionHeadings_AreMatchedCaseInsensitivelyWithSynonyms()
    {
        var readme = "# Demo\n" + Padding(200) + "\n## GETTING STARTED\nx\n## Examples\nx\n## About\nx\n## Licence\nx\n";

        Assert.True(_checker.Check(Repo(readme), _rules).Passed);
    }

    [Theory]
    [InlineData("## Run the app")]
    [InlineData("## Running locally")]
    [InlineData("## Setup & Run")]
    public void RunHeadings_CountAsUsage(string heading)
    {
        var rules = new RuleConfig { MinReadmeLength = 10, RequiredReadmeSections = ["usage"] };

        Assert.True(_checker.Check(Repo($"# Demo\nsome text here!!\n{heading}\nnpm start"), rules).Passed);
    }

    [Fact]
    public void RequiredSections_CanBeReducedByRules()
    {
        var rules = new RuleConfig { MinReadmeLength = 10, RequiredReadmeSections = ["license"] };

        var outcome = _checker.Check(Repo("# Demo\nhello world!!\n## License\nMIT"), rules);

        Assert.True(outcome.Passed);
    }
}

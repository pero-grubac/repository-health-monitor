using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Tests.Checkers;

public class DescriptionCheckerTests
{
    private readonly DescriptionChecker _checker = new();

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Scans repositories", true)]
    public void Description_MustBeNonBlank(string? description, bool passes)
    {
        var outcome = _checker.Check(new RepositoryData { Name = "demo", Description = description }, new RuleConfig());

        Assert.Equal(passes, outcome.Passed);
    }
}

public class GitignoreCheckerTests
{
    private readonly GitignoreChecker _checker = new();

    private CheckOutcome Run(string? content, params string[] paths) =>
        _checker.Check(new RepositoryData { Name = "demo", GitignoreContent = content, FilePaths = paths }, new RuleConfig());

    [Fact]
    public void NoFile_ScoresZero()
    {
        var outcome = Run(null, "README.md");

        Assert.Equal("gitignore.missing", outcome.Code);
        Assert.Equal(0, outcome.Ratio);
    }

    [Fact]
    public void FileInTreeWithoutContent_GetsBenefitOfTheDoubt()
    {
        Assert.True(Run(null, ".gitignore").Passed);
    }

    [Fact]
    public void CommentsAndBlankLines_DoNotCountAsPatterns()
    {
        var outcome = Run("# ignore stuff\n\n# more\nbin/\n", ".gitignore");

        Assert.Equal("gitignore.minimal", outcome.Code);
        Assert.Equal(0.5, outcome.Ratio);
    }

    [Fact]
    public void EnoughPatterns_Passes()
    {
        Assert.True(Run("bin/\nobj/\n.env\n", ".gitignore").Passed);
    }
}

public class CiCdCheckerTests
{
    private readonly CiCdChecker _checker = new();

    private CheckOutcome Run(params string[] paths) =>
        _checker.Check(new RepositoryData { Name = "demo", FilePaths = paths }, new RuleConfig());

    [Theory]
    [InlineData(".github/workflows/ci.yml", "GitHub Actions")]
    [InlineData(".github/workflows/deploy.yaml", "GitHub Actions")]
    [InlineData(".gitlab-ci.yml", "GitLab CI")]
    [InlineData("Jenkinsfile", "Jenkins")]
    [InlineData(".circleci/config.yml", "CircleCI")]
    [InlineData("azure-pipelines.yml", "Azure Pipelines")]
    public void KnownProviders_AreDetected(string path, string provider)
    {
        var outcome = Run("README.md", path);

        Assert.True(outcome.Passed);
        Assert.Contains(provider, outcome.Message);
    }

    [Theory]
    [InlineData(".github/workflows/notes.md")]
    [InlineData("docs/Jenkinsfile")]
    [InlineData(".github/CODEOWNERS")]
    public void LookalikeFiles_AreNotCiConfig(string path)
    {
        var outcome = Run(path);

        Assert.Equal("cicd.missing", outcome.Code);
    }
}

public class TestsCheckerTests
{
    private readonly TestsChecker _checker = new();

    private CheckOutcome Run(params string[] paths) =>
        _checker.Check(new RepositoryData { Name = "demo", FilePaths = paths }, new RuleConfig());

    [Theory]
    [InlineData("src/utils.test.ts")]
    [InlineData("src/utils.spec.js")]
    [InlineData("pkg/handler_test.go")]
    [InlineData("tests/test_api.py")]
    [InlineData("test_api.py")]
    [InlineData("Api.Tests/ReadmeCheckerTests.cs")]
    [InlineData("src/main/java/FooTest.java")]
    [InlineData("tests/fixtures/data.json")]
    [InlineData("MyApp.Tests/Helpers/Fixture.cs")]
    public void TestFilesAndFolders_AreDetected(string path)
    {
        Assert.True(Run("README.md", path).Passed);
    }

    [Fact]
    public void ConfigWithoutTests_GetsHalfCredit()
    {
        var outcome = Run("jest.config.js", "src/index.ts");

        Assert.Equal("tests.config_only", outcome.Code);
        Assert.Equal(0.5, outcome.Ratio);
    }

    [Fact]
    public void NoTests_ScoresZero()
    {
        Assert.Equal("tests.missing", Run("src/index.ts", "README.md").Code);
    }

    [Theory]
    [InlineData("node_modules/lib/a.test.js")]
    [InlineData("vendor/pkg/tests/x.php")]
    [InlineData("src/node_modules/left-pad/left-pad.spec.js")]
    public void VendoredCode_IsIgnored(string path)
    {
        Assert.Equal("tests.missing", Run(path).Code);
    }

    [Fact]
    public void Contest_IsNotATestFolder()
    {
        // "contest" ends with "test" but is not a test folder name.
        Assert.Equal("tests.missing", Run("contest/readme.txt").Code);
    }
}

public class ActivityCheckerTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private readonly ActivityChecker _checker = new(new FixedClock(Now));
    private readonly RuleConfig _rules = new() { InactiveAfterDays = 180 };

    private CheckOutcome Run(int? daysAgo) => _checker.Check(
        new RepositoryData { Name = "demo", LastCommitAt = daysAgo is null ? null : Now.AddDays(-daysAgo.Value) }, _rules);

    [Theory]
    [InlineData(0, "activity.ok")]
    [InlineData(180, "activity.ok")]
    [InlineData(181, "activity.stale")]
    [InlineData(360, "activity.stale")]
    [InlineData(361, "activity.inactive")]
    public void Thresholds(int daysAgo, string code)
    {
        Assert.Equal(code, Run(daysAgo).Code);
    }

    [Fact]
    public void NoCommits_IsUnknown()
    {
        Assert.Equal("activity.unknown", Run(null).Code);
    }

    [Fact]
    public void Limit_FollowsTheRule()
    {
        _rules.InactiveAfterDays = 30;

        Assert.Equal("activity.stale", Run(45).Code);
    }
}

public class DefaultWeightsTests
{
    [Fact]
    public void AllCheckers_AddUpToOneHundred()
    {
        IChecker[] all =
        [
            new ReadmeChecker(), new LicenseChecker(), new TestsChecker(), new CiCdChecker(),
            new GitignoreChecker(), new ActivityChecker(TimeProvider.System), new DescriptionChecker(),
        ];

        Assert.Equal(100, all.Sum(c => c.Defaults.MaxScore));
        Assert.Equal(all.Length, all.Select(c => c.Key).Distinct().Count());
    }
}

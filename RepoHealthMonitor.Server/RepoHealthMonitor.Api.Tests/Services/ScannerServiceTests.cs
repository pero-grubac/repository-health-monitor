using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Services;

public class ScannerServiceTests : IDisposable
{
    private const int CheckerCount = 7;

    private readonly FakeGitHubClient _github = new();
    private readonly AppDbContext _db = TestDbContext.Create();
    private readonly MutableClock _clock = new(new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero));

    public void Dispose() => _db.Dispose();

    private ScannerService Scanner => new(
        _github,
        [
            new ReadmeChecker(), new LicenseChecker(), new TestsChecker(), new CiCdChecker(),
            new GitignoreChecker(), new ActivityChecker(_clock), new DescriptionChecker(),
        ],
        new ScoreCalculator(),
        new RepositorySyncService(_github, _db),
        new RuleService(_db),
        new IssueTracker(_db),
        _db,
        _clock,
        NullLogger<ScannerService>.Instance);

    /// <summary>A repository that passes every check.</summary>
    private RepositoryData Good(string name) => new()
    {
        Name = name,
        Description = "A useful project",
        Language = "C#",
        ReadmeContent = "# Demo\n" + new string('x', 250) + "\n## Installation\nx\n## Usage\nx\n## License\nMIT\n",
        LicenseSpdxId = "MIT",
        GitignoreContent = "bin/\nobj/\n.env\n",
        FilePaths = [".gitignore", ".github/workflows/ci.yml", "tests/a.test.ts", "README.md"],
        LastCommitAt = _clock.GetUtcNow().AddDays(-1),
    };

    /// <summary>A repository that fails every check.</summary>
    private static RepositoryData Bare(string name) => new() { Name = name };

    private Task<int> OpenIssues() => _db.Issues.CountAsync(i => i.ClosedAt == null);

    [Fact]
    public async Task HealthyRepo_ScoresHundred_AndSavesTheFullResult()
    {
        _github.Add(1, "alpha", Good("alpha"));

        var run = await Scanner.RunAsync(TriggerType.Manual);

        Assert.Equal(ScanStatus.Completed, run.Status);
        Assert.Equal(TriggerType.Manual, run.TriggerType);
        Assert.Equal(1, run.RepositoriesScanned);
        Assert.Equal(_clock.Now, run.FinishedAt);

        var repo = await _db.Repositories.SingleAsync();
        Assert.Equal(100, repo.LatestScore);
        Assert.Equal(_clock.Now, repo.LastScannedAt);

        var result = await _db.ScanResults.Include(r => r.CheckResults).SingleAsync();
        Assert.Equal(100, result.HealthScore);
        Assert.Equal(CheckerCount, result.CheckResults.Count);
        Assert.All(result.CheckResults, c => Assert.True(c.Passed));
        Assert.Equal(0, await OpenIssues());
    }

    [Fact]
    public async Task BareRepo_OpensOneIssuePerFailedCheck()
    {
        _github.Add(1, "alpha", Bare("alpha"));

        await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(0, (await _db.Repositories.SingleAsync()).LatestScore);
        Assert.Equal(CheckerCount, await OpenIssues());
        var readme = await _db.Issues.SingleAsync(i => i.CheckerKey == "readme");
        Assert.Equal("readme.missing", readme.Code);
        Assert.Equal(Severity.Critical, readme.Severity);
    }

    [Fact]
    public async Task Rescan_DoesNotDuplicateOpenIssues()
    {
        _github.Add(1, "alpha", Bare("alpha"));

        await Scanner.RunAsync(TriggerType.Scheduled);
        await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(CheckerCount, await _db.Issues.CountAsync());
        Assert.Equal(CheckerCount, await OpenIssues());
        Assert.Equal(2, await _db.ScanResults.CountAsync());
    }

    [Fact]
    public async Task FixedProblems_CloseTheirIssues()
    {
        _github.Add(1, "alpha", Bare("alpha"));
        await Scanner.RunAsync(TriggerType.Scheduled);

        _clock.Advance(TimeSpan.FromDays(7));
        _github.Data["alpha"] = Good("alpha");
        await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(0, await OpenIssues());
        Assert.All(await _db.Issues.ToListAsync(), i => Assert.Equal(_clock.Now, i.ClosedAt));
    }

    [Fact]
    public async Task ProblemThatComesBack_OpensANewIssueAndKeepsTheHistory()
    {
        _github.Add(1, "alpha", Bare("alpha"));
        await Scanner.RunAsync(TriggerType.Scheduled);
        _github.Data["alpha"] = Good("alpha");
        await Scanner.RunAsync(TriggerType.Scheduled);

        _github.Data["alpha"] = Bare("alpha");
        await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(CheckerCount * 2, await _db.Issues.CountAsync());
        Assert.Equal(CheckerCount, await OpenIssues());
    }

    [Fact]
    public async Task ChangedFailureMode_ClosesTheOldIssueAndOpensTheNewOne()
    {
        var tooShort = Good("alpha") with { ReadmeContent = "# Demo\ntiny" };
        var noSections = Good("alpha") with { ReadmeContent = "# Demo\n" + new string('x', 300) };
        _github.Add(1, "alpha", tooShort);
        await Scanner.RunAsync(TriggerType.Scheduled);

        _github.Data["alpha"] = noSections;
        await Scanner.RunAsync(TriggerType.Scheduled);

        var readmeIssues = await _db.Issues.Where(i => i.CheckerKey == "readme").ToListAsync();
        Assert.Equal(2, readmeIssues.Count);
        Assert.NotNull(readmeIssues.Single(i => i.Code == "readme.too_short").ClosedAt);
        Assert.Null(readmeIssues.Single(i => i.Code == "readme.missing_sections").ClosedAt);
    }

    [Fact]
    public async Task UntrackedRepos_AreNotScanned()
    {
        _github.Add(1, "forked", Bare("forked"), fork: true);

        var run = await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(ScanStatus.Completed, run.Status);
        Assert.Equal(0, run.RepositoriesScanned);
        Assert.Equal(0, await _db.ScanResults.CountAsync());
    }

    [Fact]
    public async Task OneFailingRepo_IsCounted_TheRestContinue_AndItsScoreIsKept()
    {
        _github.Add(1, "alpha", Good("alpha"));
        _github.Add(2, "beta", Good("beta"));
        await Scanner.RunAsync(TriggerType.Scheduled);

        _github.FailingRepos.Add("alpha");
        _github.Data["beta"] = Bare("beta");
        var run = await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(ScanStatus.Completed, run.Status);
        Assert.Equal(1, run.RepositoriesScanned);
        Assert.Equal(1, run.RepositoriesFailed);
        Assert.Equal(100, (await _db.Repositories.SingleAsync(r => r.Name == "alpha")).LatestScore);
        Assert.Equal(0, (await _db.Repositories.SingleAsync(r => r.Name == "beta")).LatestScore);
    }

    [Fact]
    public async Task EveryRepoFailing_MarksTheRunFailed()
    {
        _github.Add(1, "alpha", Good("alpha"));
        _github.Add(2, "beta", Good("beta"));
        _github.FailingRepos.UnionWith(["alpha", "beta"]);

        var run = await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(ScanStatus.Failed, run.Status);
        Assert.Equal(2, run.RepositoriesFailed);
        Assert.Contains("All 2", run.ErrorMessage);
    }

    [Fact]
    public async Task GitHubBeingDown_FailsTheRunInsteadOfThrowing()
    {
        _github.ListFails = true;

        var run = await Scanner.RunAsync(TriggerType.Scheduled);

        Assert.Equal(ScanStatus.Failed, run.Status);
        Assert.Equal("GitHub is down", run.ErrorMessage);
        Assert.NotNull(run.FinishedAt);
        Assert.Equal(1, await _db.ScanRuns.CountAsync());
    }

    [Fact]
    public async Task GlobalRules_AreSeededOnceWithDefaults()
    {
        await Scanner.RunAsync(TriggerType.Scheduled);
        await Scanner.RunAsync(TriggerType.Scheduled);

        var global = await _db.RuleConfigs.SingleAsync(r => r.RepositoryId == null);
        Assert.Equal(200, global.MinReadmeLength);
        Assert.Equal(180, global.InactiveAfterDays);
    }

    [Fact]
    public async Task PerRepoOverride_ReplacesTheGlobalRules()
    {
        _github.Add(1, "alpha", Bare("alpha"));
        _github.Add(2, "beta", Bare("beta"));
        await new RepositorySyncService(_github, _db).SyncAsync();
        var alpha = await _db.Repositories.SingleAsync(r => r.Name == "alpha");
        _db.RuleConfigs.Add(new RuleConfig
        {
            RepositoryId = alpha.Id,
            Checks = { ["readme"] = new CheckSetting { Enabled = false } },
        });
        await _db.SaveChangesAsync();

        await Scanner.RunAsync(TriggerType.Scheduled);

        var alphaChecks = await _db.CheckResults.CountAsync(c => c.ScanResult.RepositoryId == alpha.Id);
        var betaChecks = await _db.CheckResults.CountAsync(c => c.ScanResult.RepositoryId != alpha.Id);
        Assert.Equal(CheckerCount - 1, alphaChecks);
        Assert.Equal(CheckerCount, betaChecks);
        Assert.False(await _db.Issues.AnyAsync(i => i.RepositoryId == alpha.Id && i.CheckerKey == "readme"));
    }

    [Fact]
    public async Task DisablingACheck_ClosesItsOpenIssue()
    {
        _github.Add(1, "alpha", Bare("alpha"));
        await Scanner.RunAsync(TriggerType.Scheduled);

        var global = await new RuleService(_db).GetGlobalAsync();
        global.Checks = new() { ["readme"] = new CheckSetting { Enabled = false } };
        await _db.SaveChangesAsync();
        _clock.Advance(TimeSpan.FromDays(7));
        await Scanner.RunAsync(TriggerType.Scheduled);

        var readme = await _db.Issues.SingleAsync(i => i.CheckerKey == "readme");
        Assert.Equal(_clock.Now, readme.ClosedAt);
        Assert.Equal(CheckerCount - 1, await OpenIssues());
    }

    [Fact]
    public async Task ScoreHistory_GrowsWithEachScan()
    {
        _github.Add(1, "alpha", Bare("alpha"));
        await Scanner.RunAsync(TriggerType.Scheduled);

        _clock.Advance(TimeSpan.FromDays(7));
        _github.Data["alpha"] = Good("alpha");
        await Scanner.RunAsync(TriggerType.Scheduled);

        var scores = await _db.ScanResults.OrderBy(r => r.ScannedAt).Select(r => r.HealthScore).ToListAsync();
        Assert.Equal([0, 100], scores);
        Assert.Equal(2, await _db.ScanRuns.CountAsync());
    }
}

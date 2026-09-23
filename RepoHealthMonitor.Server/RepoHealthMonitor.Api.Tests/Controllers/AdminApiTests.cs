using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

/// <summary>The admin read API and the scan trigger, through real HTTP.</summary>
public class AdminApiTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;
    private static int _nextGitHubId = 5000;

    public AdminApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private DateTimeOffset Now => _factory.Clock.Now;
    private TokenService Tokens => _factory.Services.GetRequiredService<TokenService>();
    private string Admin => Tokens.IssueAdmin(ApiFactory.AdminGitHubId, "admin").Token;

    private async Task<string> Friend()
    {
        var passcode = new Passcode { Label = "Anna", CodeHash = Guid.NewGuid().ToString("N"), ExpiresAt = Now.AddHours(6) };
        await _factory.SeedAsync(async db => await db.Passcodes.AddAsync(passcode));
        return Tokens.IssueFriend(passcode.Id, "Anna", passcode.ExpiresAt).Token;
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? session = null, bool csrf = true)
    {
        var request = new HttpRequestMessage(method, url);
        if (session is not null) request.Headers.Add("Cookie", $"rh_session={session}");
        if (csrf && method != HttpMethod.Get) request.Headers.Add("X-Requested-With", "test");
        return _client.SendAsync(request);
    }

    private async Task<JsonElement> GetJson(string url)
    {
        var response = await Send(HttpMethod.Get, url, Admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Repository> Repo(string name, int? score = null, bool isPublic = false, bool friends = false,
        bool tracked = true, bool fork = false, bool archived = false)
    {
        var repo = new Repository
        {
            GitHubId = Interlocked.Increment(ref _nextGitHubId),
            Name = name,
            FullName = $"pero-grubac/{name}",
            Description = $"{name} description",
            Language = "C#",
            HtmlUrl = $"https://github.com/pero-grubac/{name}",
            IsPublic = isPublic,
            IsFriendVisible = friends,
            IsTracked = tracked,
            IsFork = fork,
            IsArchived = archived,
            LatestScore = score,
            LastScannedAt = score is null ? null : Now,
        };
        await _factory.SeedAsync(async db => await db.Repositories.AddAsync(repo));
        return repo;
    }

    /// <summary>A completed scan run at <paramref name="startedAt"/> with one result per (repo, score) pair.</summary>
    private async Task<ScanRun> Run(DateTimeOffset startedAt, ScanStatus status = ScanStatus.Completed,
        params (Repository Repo, int Score)[] results)
    {
        var run = new ScanRun
        {
            TriggerType = TriggerType.Scheduled, Status = status, StartedAt = startedAt,
            FinishedAt = startedAt.AddSeconds(12), RepositoriesScanned = results.Length,
        };
        await _factory.SeedAsync(async db =>
        {
            db.ScanRuns.Add(run);
            foreach (var (repo, score) in results)
                db.ScanResults.Add(new ScanResult { ScanRun = run, RepositoryId = repo.Id, HealthScore = score, ScannedAt = startedAt });
            await Task.CompletedTask;
        });
        return run;
    }

    private async Task<Issue> IssueOn(Repository repo, string key, Severity severity, string title,
        DateTimeOffset openedAt, DateTimeOffset? closedAt = null)
    {
        var issue = new Issue
        {
            RepositoryId = repo.Id, CheckerKey = key, Code = $"{key}.{Guid.NewGuid():N}", Severity = severity,
            Title = title, OpenedAt = openedAt, ClosedAt = closedAt,
        };
        await _factory.SeedAsync(async db => await db.Issues.AddAsync(issue));
        return issue;
    }

    private static IEnumerable<string> Names(JsonElement array, string property = "name") =>
        array.EnumerateArray().Select(e => e.GetProperty(property).GetString()!);

    // ---- who may call the admin API ----------------------------------------------------------------

    public static TheoryData<string, string> AdminEndpoints => new()
    {
        { "GET", "/api/admin/repos" },
        { "GET", "/api/admin/repos/1" },
        { "GET", "/api/admin/scans" },
        { "GET", "/api/admin/scans/1" },
        { "GET", "/api/admin/issues" },
        { "GET", "/api/admin/analytics" },
        { "GET", "/api/admin/checks" },
        { "POST", "/api/admin/scans" },
    };

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task Guests_AreTurnedAwayEverywhere(string method, string url)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(new HttpMethod(method), url)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task Friends_AreForbiddenEverywhere(string method, string url)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(new HttpMethod(method), url, await Friend())).StatusCode);
    }

    [Fact]
    public async Task ARefusedRequestToStartAScan_StartsNothing()
    {
        await Send(HttpMethod.Post, "/api/admin/scans");
        await Send(HttpMethod.Post, "/api/admin/scans", await Friend());

        await _factory.Services.GetRequiredService<ScanCoordinator>().WaitUntilIdleAsync();
        var runs = await GetJson("/api/admin/scans");
        Assert.Equal(0, runs.GetArrayLength());
    }

    [Fact]
    public async Task AdminResponses_AreNeverCached()
    {
        foreach (var url in new[] { "/api/admin/repos", "/api/admin/scans", "/api/admin/issues", "/api/admin/analytics", "/api/admin/checks" })
            Assert.True((await Send(HttpMethod.Get, url, Admin)).Headers.CacheControl?.NoStore, url);
    }

    // ---- repositories ------------------------------------------------------------------------------

    [Fact]
    public async Task Repos_ListsEverythingWithItsVisibilityFlags_SortedByName()
    {
        await Repo("zeta", 90, isPublic: true);
        await Repo("Alpha", 55, friends: true);
        await Repo("hidden", 40);
        await Repo("forked", 30, tracked: false, fork: true);
        await Repo("old", 20, tracked: false, archived: true);

        var json = await GetJson("/api/admin/repos");
        var repos = json.GetProperty("repos");

        Assert.Equal(["Alpha", "forked", "hidden", "old", "zeta"], Names(repos));
        var alpha = repos.EnumerateArray().First(r => r.GetProperty("name").GetString() == "Alpha");
        Assert.True(alpha.GetProperty("isFriendVisible").GetBoolean());
        Assert.False(alpha.GetProperty("isPublic").GetBoolean());
        var forked = repos.EnumerateArray().First(r => r.GetProperty("name").GetString() == "forked");
        Assert.True(forked.GetProperty("isFork").GetBoolean());
        Assert.False(forked.GetProperty("isTracked").GetBoolean());
    }

    [Fact]
    public async Task Repos_SummaryCountsTheAudiences_AndIgnoresUntrackedReposInScores()
    {
        var pub = await Repo("pub", 90, isPublic: true);
        await Repo("friends", 60, friends: true);
        await Repo("hidden", 10);
        await Repo("untracked", 100, isPublic: true, tracked: false);
        await IssueOn(pub, "readme", Severity.Info, "x", Now);

        var summary = (await GetJson("/api/admin/repos")).GetProperty("summary");

        Assert.Equal(4, summary.GetProperty("total").GetInt32());
        Assert.Equal(3, summary.GetProperty("tracked").GetInt32());
        Assert.Equal(1, summary.GetProperty("public").GetInt32());
        Assert.Equal(1, summary.GetProperty("friendsOnly").GetInt32());
        Assert.Equal(1, summary.GetProperty("hidden").GetInt32());
        Assert.Equal(53, summary.GetProperty("averageScore").GetInt32()); // (90 + 60 + 10) / 3, the 100 is untracked
        Assert.Equal(1, summary.GetProperty("passing").GetInt32());
        Assert.Equal(1, summary.GetProperty("warning").GetInt32());
        Assert.Equal(1, summary.GetProperty("critical").GetInt32());
        Assert.Equal(1, summary.GetProperty("openIssues").GetInt32());
    }

    [Fact]
    public async Task Repos_ShowTheScoreChangeSinceThePreviousScan()
    {
        var improving = await Repo("improving", 70);
        var single = await Repo("single", 50);
        await Run(Now.AddDays(-14), results: [(improving, 50)]);
        await Run(Now.AddDays(-7), results: [(improving, 60), (single, 50)]);
        await Run(Now, results: [(improving, 70)]);

        var repos = (await GetJson("/api/admin/repos")).GetProperty("repos").EnumerateArray().ToList();

        Assert.Equal(10, repos.First(r => r.GetProperty("name").GetString() == "improving").GetProperty("scoreChange").GetInt32());
        Assert.Equal(JsonValueKind.Null, repos.First(r => r.GetProperty("name").GetString() == "single").GetProperty("scoreChange").ValueKind);
    }

    [Fact]
    public async Task Repo_DetailShowsAHiddenReposFlagsChecksIssuesAndHistory()
    {
        var repo = await Repo("hidden-one", 45);
        await _factory.SeedAsync(async db =>
        {
            var run = new ScanRun { Status = ScanStatus.Completed };
            db.ScanRuns.Add(run);
            db.ScanResults.Add(new ScanResult
            {
                ScanRun = run, RepositoryId = repo.Id, HealthScore = 45, ScannedAt = Now,
                CheckResults = [new CheckResult { CheckerKey = "readme", Code = "readme.missing", Message = "No README", Severity = Severity.Critical }],
            });
            await Task.CompletedTask;
        });
        await IssueOn(repo, "readme", Severity.Critical, "No README", Now);

        var detail = await GetJson($"/api/admin/repos/{repo.Id}");

        Assert.Equal("hidden-one", detail.GetProperty("repo").GetProperty("name").GetString());
        Assert.False(detail.GetProperty("repo").GetProperty("isPublic").GetBoolean());
        Assert.Equal("README", detail.GetProperty("checks")[0].GetProperty("name").GetString());
        Assert.Equal(1, detail.GetProperty("openIssues").GetArrayLength());
        Assert.Equal(1, detail.GetProperty("history").GetArrayLength());
    }

    [Fact]
    public async Task Repo_DetailForAnUnknownIdIsNotFound()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/admin/repos/99999", Admin)).StatusCode);
    }

    // ---- scans -------------------------------------------------------------------------------------

    [Fact]
    public async Task Scans_ListNewestFirst_WithTheAverageScoreAndChangeVersusTheRunBefore()
    {
        var a = await Repo("a");
        var b = await Repo("b");
        await Run(Now.AddDays(-14), results: [(a, 40), (b, 60)]);           // avg 50
        await Run(Now.AddDays(-7), results: [(a, 60), (b, 60)]);            // avg 60, +10
        await Run(Now, results: [(a, 50), (b, 50)]);                        // avg 50, -10

        var runs = (await GetJson("/api/admin/scans")).EnumerateArray().ToList();

        Assert.Equal([50, 60, 50], runs.Select(r => r.GetProperty("averageScore").GetInt32()));
        Assert.Equal(-10, runs[0].GetProperty("averageChange").GetInt32());
        Assert.Equal(10, runs[1].GetProperty("averageChange").GetInt32());
        Assert.Equal(JsonValueKind.Null, runs[2].GetProperty("averageChange").ValueKind); // nothing before the oldest
        Assert.Equal(12, runs[0].GetProperty("seconds").GetDouble());
    }

    [Fact]
    public async Task Scans_TheOldestShownRunIsStillComparedWithTheOneJustOutsideTheLimit()
    {
        var a = await Repo("a");
        await Run(Now.AddDays(-14), results: [(a, 40)]);
        await Run(Now.AddDays(-7), results: [(a, 60)]);
        await Run(Now, results: [(a, 70)]);

        var runs = (await GetJson("/api/admin/scans?limit=2")).EnumerateArray().ToList();

        Assert.Equal(2, runs.Count);
        Assert.Equal(20, runs[1].GetProperty("averageChange").GetInt32()); // 60 vs the 40 that is not listed
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-3)]
    public async Task Scans_RejectAnImpossibleLimit(int limit)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, $"/api/admin/scans?limit={limit}", Admin)).StatusCode);
    }

    [Fact]
    public async Task Scans_ARunWithoutResultsHasNoAverage()
    {
        await Run(Now, ScanStatus.Failed);

        var run = (await GetJson("/api/admin/scans"))[0];

        Assert.Equal("Failed", run.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("averageScore").ValueKind);
    }

    [Fact]
    public async Task ScanDetail_ShowsEachReposScoreChangeAndIssuesOpenedAndClosedDuringTheRun()
    {
        var alpha = await Repo("alpha");
        var beta = await Repo("beta");
        var first = Now.AddDays(-7);
        await Run(first, results: [(alpha, 40), (beta, 80)]);
        var second = await Run(Now, results: [(alpha, 60), (beta, 80)]);
        // During the second run: alpha opened one issue and closed one; beta had an old, untouched issue.
        await IssueOn(alpha, "readme", Severity.Critical, "opened now", opened(Now));
        await IssueOn(alpha, "cicd", Severity.Warning, "fixed now", opened(first), closedAt: Now);
        await IssueOn(beta, "tests", Severity.Warning, "old", opened(first.AddDays(-30)));
        DateTimeOffset opened(DateTimeOffset at) => at;

        var detail = await GetJson($"/api/admin/scans/{second.Id}");
        var results = detail.GetProperty("results").EnumerateArray().ToList();

        Assert.Equal(["alpha", "beta"], results.Select(r => r.GetProperty("repositoryName").GetString()));
        Assert.Equal(20, results[0].GetProperty("change").GetInt32());
        Assert.Equal(1, results[0].GetProperty("issuesOpened").GetInt32());
        Assert.Equal(1, results[0].GetProperty("issuesClosed").GetInt32());
        Assert.Equal(0, results[1].GetProperty("change").GetInt32());
        Assert.Equal(0, results[1].GetProperty("issuesOpened").GetInt32());
        Assert.Equal("Warning", results[0].GetProperty("status").GetString());
        Assert.Equal(70, detail.GetProperty("run").GetProperty("averageScore").GetInt32());
        Assert.Equal(10, detail.GetProperty("run").GetProperty("averageChange").GetInt32()); // 70 vs 60
    }

    [Fact]
    public async Task ScanDetail_TheFirstScanOfARepoHasNoChange_AndAnUnknownRunIsNotFound()
    {
        var repo = await Repo("fresh");
        var run = await Run(Now, results: [(repo, 55)]);

        var detail = await GetJson($"/api/admin/scans/{run.Id}");

        Assert.Equal(JsonValueKind.Null, detail.GetProperty("results")[0].GetProperty("change").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/admin/scans/99999", Admin)).StatusCode);
    }

    // ---- starting a scan ---------------------------------------------------------------------------

    [Fact]
    public async Task StartingAScan_Returns202WithARunIdThatCompletes()
    {
        _factory.GitHub.Add(1, "alpha", GoodData("alpha"));

        var response = await Send(HttpMethod.Post, "/api/admin/scans", Admin);
        var runId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("runId").GetInt32();
        await _factory.Services.GetRequiredService<ScanCoordinator>().WaitUntilIdleAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($"/api/admin/scans/{runId}", response.Headers.Location?.ToString());
        var run = (await GetJson($"/api/admin/scans/{runId}")).GetProperty("run");
        Assert.Equal("Completed", run.GetProperty("status").GetString());
        Assert.Equal("Manual", run.GetProperty("trigger").GetString());
        Assert.Equal(1, run.GetProperty("repositoriesScanned").GetInt32());
    }

    [Fact]
    public async Task StartingASecondScanWhileOneRuns_IsAConflict()
    {
        _factory.GitHub.Blocker = new TaskCompletionSource();

        var first = await Send(HttpMethod.Post, "/api/admin/scans", Admin);
        var second = await Send(HttpMethod.Post, "/api/admin/scans", Admin);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);

        _factory.GitHub.Blocker.SetResult();
        await _factory.Services.GetRequiredService<ScanCoordinator>().WaitUntilIdleAsync();
        Assert.Equal(1, (await GetJson("/api/admin/scans")).GetArrayLength());
    }

    [Fact]
    public async Task StartingAScan_NeedsTheCsrfHeader()
    {
        var response = await Send(HttpMethod.Post, "/api/admin/scans", Admin, csrf: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private RepositoryData GoodData(string name) => new()
    {
        Name = name,
        Description = "A useful project",
        ReadmeContent = "# Demo\n" + new string('x', 250) + "\n## Installation\nx\n## Usage\nx\n",
        LicenseSpdxId = "MIT",
        GitignoreContent = "bin/\nobj/\n.env\n",
        FilePaths = [".gitignore", ".github/workflows/ci.yml", "tests/a.test.ts"],
        LastCommitAt = Now.AddDays(-1),
    };

    // ---- issues ------------------------------------------------------------------------------------

    [Fact]
    public async Task Issues_DefaultToOpenOnes_MostSevereThenNewestFirst()
    {
        var repo = await Repo("r");
        await IssueOn(repo, "tests", Severity.Warning, "warning-new", Now.AddDays(-1));
        await IssueOn(repo, "tests", Severity.Warning, "warning-old", Now.AddDays(-9));
        await IssueOn(repo, "readme", Severity.Critical, "critical", Now.AddDays(-3));
        await IssueOn(repo, "description", Severity.Info, "info", Now.AddDays(-2));
        await IssueOn(repo, "cicd", Severity.Warning, "closed", Now.AddDays(-20), Now.AddDays(-2));

        var json = await GetJson("/api/admin/issues");

        Assert.Equal(["critical", "warning-new", "warning-old", "info"], Names(json.GetProperty("items"), "title"));
        Assert.Equal(4, json.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Issues_ClosedAndAllStates()
    {
        var repo = await Repo("r");
        await IssueOn(repo, "tests", Severity.Warning, "open", Now.AddDays(-1));
        await IssueOn(repo, "cicd", Severity.Warning, "fixed-recently", Now.AddDays(-20), Now.AddDays(-1));
        await IssueOn(repo, "readme", Severity.Critical, "fixed-earlier", Now.AddDays(-40), Now.AddDays(-10));

        var closed = await GetJson("/api/admin/issues?state=closed");
        var all = await GetJson("/api/admin/issues?state=all");

        Assert.Equal(["fixed-recently", "fixed-earlier"], Names(closed.GetProperty("items"), "title"));
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal("open", Names(all.GetProperty("items"), "title").First()); // open ones come first
    }

    [Fact]
    public async Task Issues_FilterByRepoSeverityAndCheck_AndTheSummaryIgnoresTheFilters()
    {
        var a = await Repo("a");
        var b = await Repo("b");
        await IssueOn(a, "readme", Severity.Critical, "a-readme", Now);
        await IssueOn(a, "tests", Severity.Warning, "a-tests", Now);
        await IssueOn(b, "readme", Severity.Critical, "b-readme", Now);

        Assert.Equal(["a-readme", "a-tests"], Names((await GetJson($"/api/admin/issues?repoId={a.Id}")).GetProperty("items"), "title").Order());
        Assert.Equal(["a-tests"], Names((await GetJson("/api/admin/issues?severity=warning")).GetProperty("items"), "title"));
        Assert.Equal(["a-readme", "b-readme"], Names((await GetJson("/api/admin/issues?check=readme")).GetProperty("items"), "title").Order());
        Assert.Equal(["a-readme"], Names((await GetJson($"/api/admin/issues?repoId={a.Id}&check=readme")).GetProperty("items"), "title"));

        var summary = (await GetJson("/api/admin/issues?check=tests")).GetProperty("summary");
        Assert.Equal(3, summary.GetProperty("open").GetInt32());
        Assert.Equal(2, summary.GetProperty("critical").GetInt32());
        Assert.Equal(1, summary.GetProperty("warning").GetInt32());
    }

    [Fact]
    public async Task Issues_SummaryCountsClosedIssuesOfTheLastThirtyDaysOnly()
    {
        var repo = await Repo("r");
        await IssueOn(repo, "tests", Severity.Warning, "inside", Now.AddDays(-60), Now.AddDays(-29));
        await IssueOn(repo, "cicd", Severity.Warning, "outside", Now.AddDays(-90), Now.AddDays(-31));

        var summary = (await GetJson("/api/admin/issues")).GetProperty("summary");

        Assert.Equal(1, summary.GetProperty("closedLast30Days").GetInt32());
    }

    [Fact]
    public async Task Issues_ArePaged_AndTheTotalIsTheWholeFilteredCount()
    {
        var repo = await Repo("r");
        for (var i = 0; i < 7; i++)
            await IssueOn(repo, "tests", Severity.Warning, $"issue-{i}", Now.AddMinutes(-i));

        var page2 = await GetJson("/api/admin/issues?page=2&pageSize=3");

        Assert.Equal(7, page2.GetProperty("total").GetInt32());
        Assert.Equal(2, page2.GetProperty("page").GetInt32());
        Assert.Equal(["issue-3", "issue-4", "issue-5"], Names(page2.GetProperty("items"), "title"));
        Assert.Equal(["issue-6"], Names((await GetJson("/api/admin/issues?page=3&pageSize=3")).GetProperty("items"), "title"));
        Assert.Equal(0, (await GetJson("/api/admin/issues?page=9&pageSize=3")).GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("state=sideways")]
    [InlineData("severity=catastrophic")]
    public async Task Issues_RejectNonsenseQueries(string query)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, $"/api/admin/issues?{query}", Admin)).StatusCode);
    }

    [Fact]
    public async Task Issues_CarryTheRepoNameAndAReadableCheckName()
    {
        var repo = await Repo("named");
        await IssueOn(repo, "cicd", Severity.Warning, "x", Now);
        await IssueOn(repo, "custom", Severity.Warning, "y", Now);

        var items = (await GetJson("/api/admin/issues")).GetProperty("items").EnumerateArray().ToList();

        Assert.All(items, i => Assert.Equal("named", i.GetProperty("repositoryName").GetString()));
        Assert.Contains(items, i => i.GetProperty("checkName").GetString() == "CI/CD");
        Assert.Contains(items, i => i.GetProperty("checkName").GetString() == "custom");
    }

    // ---- checks ------------------------------------------------------------------------------------

    [Fact]
    public async Task Checks_ListEveryCheckerWithItsDefaultWeightAndSeverity()
    {
        var checks = (await GetJson("/api/admin/checks")).EnumerateArray().ToList();

        Assert.Equal(7, checks.Count);
        Assert.Equal(["readme", "license", "tests", "cicd", "gitignore", "activity", "description"],
            checks.Select(c => c.GetProperty("key").GetString()));
        Assert.Equal(100, checks.Sum(c => c.GetProperty("defaultMaxScore").GetInt32()));
        var readme = checks[0];
        Assert.Equal("README", readme.GetProperty("name").GetString());
        Assert.Equal(25, readme.GetProperty("defaultMaxScore").GetInt32());
        Assert.Equal("Critical", readme.GetProperty("defaultSeverity").GetString());
    }

    // ---- analytics ---------------------------------------------------------------------------------

    [Fact]
    public async Task Analytics_TrendCoversCompletedRunsInThePeriod_OldestFirst()
    {
        var a = await Repo("a");
        var b = await Repo("b");
        await Run(Now.AddDays(-100), results: [(a, 10), (b, 10)]);                  // outside the period
        await Run(Now.AddDays(-30), results: [(a, 40), (b, 60)]);                   // 50
        await Run(Now.AddDays(-20), ScanStatus.Failed, results: [(a, 0)]);          // failed: ignored
        await Run(Now.AddDays(-10), results: [(a, 60), (b, 80)]);                   // 70

        var json = await GetJson("/api/admin/analytics");

        Assert.Equal(56, json.GetProperty("days").GetInt32());
        Assert.Equal([50, 70], json.GetProperty("trend").EnumerateArray().Select(p => p.GetProperty("averageScore").GetInt32()));
        Assert.Equal(2, json.GetProperty("totalScans").GetInt32());
        Assert.Equal(20, json.GetProperty("averageScoreChange").GetInt32());
    }

    [Fact]
    public async Task Analytics_TheChangeIsNullWithFewerThanTwoPoints()
    {
        var a = await Repo("a");
        await Run(Now.AddDays(-5), results: [(a, 60)]);

        var json = await GetJson("/api/admin/analytics");

        Assert.Equal(JsonValueKind.Null, json.GetProperty("averageScoreChange").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("mostImproved").ValueKind);
    }

    [Fact]
    public async Task Analytics_ThePeriodIsAdjustable()
    {
        var a = await Repo("a");
        await Run(Now.AddDays(-100), results: [(a, 30)]);
        await Run(Now.AddDays(-5), results: [(a, 60)]);

        Assert.Equal(1, (await GetJson("/api/admin/analytics?days=30")).GetProperty("totalScans").GetInt32());
        Assert.Equal(2, (await GetJson("/api/admin/analytics?days=180")).GetProperty("totalScans").GetInt32());
    }

    [Theory]
    [InlineData(6)]
    [InlineData(366)]
    [InlineData(0)]
    public async Task Analytics_RejectAnImpossiblePeriod(int days)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, $"/api/admin/analytics?days={days}", Admin)).StatusCode);
    }

    [Fact]
    public async Task Analytics_CountsIssuesOpenedAndClosedInThePeriod()
    {
        var repo = await Repo("r");
        await IssueOn(repo, "tests", Severity.Warning, "opened-inside", Now.AddDays(-10));
        await IssueOn(repo, "cicd", Severity.Warning, "opened-and-closed-inside", Now.AddDays(-20), Now.AddDays(-5));
        await IssueOn(repo, "readme", Severity.Warning, "old-closed-inside", Now.AddDays(-200), Now.AddDays(-3));
        await IssueOn(repo, "license", Severity.Warning, "all-outside", Now.AddDays(-200), Now.AddDays(-150));

        var json = await GetJson("/api/admin/analytics");

        Assert.Equal(2, json.GetProperty("issuesOpened").GetInt32());
        Assert.Equal(2, json.GetProperty("issuesClosed").GetInt32());
    }

    [Fact]
    public async Task Analytics_MostImprovedIsTheBiggestGainBetweenAReposFirstAndLastScanInThePeriod()
    {
        var climber = await Repo("climber");
        var small = await Repo("small");
        var sinking = await Repo("sinking");
        var once = await Repo("once");
        await Run(Now.AddDays(-30), results: [(climber, 30), (small, 50), (sinking, 80)]);
        await Run(Now.AddDays(-15), results: [(climber, 55), (small, 52), (sinking, 60), (once, 99)]);
        await Run(Now.AddDays(-1), results: [(climber, 70), (small, 55), (sinking, 40)]);

        var best = (await GetJson("/api/admin/analytics")).GetProperty("mostImproved");

        Assert.Equal("climber", best.GetProperty("name").GetString());
        Assert.Equal(40, best.GetProperty("change").GetInt32());
    }

    [Fact]
    public async Task Analytics_DistributionAndScoresCoverTrackedReposOnly()
    {
        await Repo("pass", 90);
        await Repo("warn", 60);
        await Repo("crit", 10);
        await Repo("fresh", null);
        await Repo("untracked", 100, tracked: false);

        var json = await GetJson("/api/admin/analytics");
        var distribution = json.GetProperty("distribution");

        Assert.Equal(1, distribution.GetProperty("passing").GetInt32());
        Assert.Equal(1, distribution.GetProperty("warning").GetInt32());
        Assert.Equal(1, distribution.GetProperty("critical").GetInt32());
        Assert.Equal(1, distribution.GetProperty("notScanned").GetInt32());
        Assert.Equal(53, json.GetProperty("averageScore").GetInt32());
        Assert.Equal(["pass", "warn", "crit"], Names(json.GetProperty("repoScores")));
    }

    [Fact]
    public async Task Analytics_OnAnEmptySystemIsEmptyNotAnError()
    {
        var json = await GetJson("/api/admin/analytics");

        Assert.Equal(0, json.GetProperty("totalScans").GetInt32());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("averageScore").ValueKind);
        Assert.Equal(0, json.GetProperty("trend").GetArrayLength());
    }
}

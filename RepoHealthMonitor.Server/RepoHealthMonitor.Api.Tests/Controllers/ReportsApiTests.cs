using System.Net;
using System.Text;
using System.Text.Json;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

/// <summary>
/// The weekly and monthly reports. The clock is fixed to Wednesday 16 September 2026, in the week of Monday 14th
/// and the month of September, and the history is laid out so every figure can be checked by hand:
///
///   scores        20 Aug   7 Sep   14 Sep        issues (tracked repos only)
///   alpha           50      60      75           #1 alpha  critical  opened 8 Sep,  closed 15 Sep
///   bravo           50      80      70           #2 bravo  critical  opened 14 Sep, still open
///   charlie         50      50      50           #3 charlie warning  opened 1 Sep,  still open
///   delta (untracked)  90                        #4 alpha  info      opened 1 Sep,  closed 5 Sep
///   echo (tracked, never scanned)                #5 delta  critical  opened 1 Sep,  still open
///
/// A failed scan on 15 September has no results and must not count.
/// </summary>
public class ReportsApiTests : AdminApiTestBase
{
    private static DateTimeOffset At(int month, int day, int hour = 8) => new(2026, month, day, hour, 0, 0, TimeSpan.Zero);

    public ReportsApiTests() => Factory.Clock.Now = At(9, 16, 12);

    private async Task Seed()
    {
        var alpha = await Repo("alpha", audience: Audience.Public);
        var bravo = await Repo("bravo", audience: Audience.Friends);
        var charlie = await Repo("charlie");
        var delta = await Repo("delta", tracked: false);
        await Repo("echo");

        await Completed(At(8, 20), (alpha, 50), (bravo, 50), (charlie, 50), (delta, 90));
        await Completed(At(9, 7), (alpha, 60), (bravo, 80), (charlie, 50));
        await Completed(At(9, 14), (alpha, 75), (bravo, 70), (charlie, 50));
        await Run(At(9, 15), ScanStatus.Failed, []);

        await IssueOn(alpha, Severity.Critical, At(9, 8), At(9, 15));
        await IssueOn(bravo, Severity.Critical, At(9, 14));
        await IssueOn(charlie, Severity.Warning, At(9, 1));
        await IssueOn(alpha, Severity.Info, At(9, 1), At(9, 5));
        await IssueOn(delta, Severity.Critical, At(9, 1));
    }

    private Task Completed(DateTimeOffset startedAt, params (Repository Repo, int Score)[] results) =>
        Run(startedAt, ScanStatus.Completed, results);

    private async Task Run(DateTimeOffset startedAt, ScanStatus status, (Repository Repo, int Score)[] results)
    {
        var run = new ScanRun { TriggerType = TriggerType.Scheduled, Status = status, StartedAt = startedAt, FinishedAt = startedAt.AddSeconds(9), RepositoriesScanned = results.Length };
        await Factory.SeedAsync(async db =>
        {
            db.ScanRuns.Add(run);
            foreach (var (repo, score) in results)
                db.ScanResults.Add(new ScanResult { ScanRun = run, RepositoryId = repo.Id, HealthScore = score, ScannedAt = startedAt });
            await Task.CompletedTask;
        });
    }

    private static int _issue;

    private async Task IssueOn(Repository repo, Severity severity, DateTimeOffset openedAt, DateTimeOffset? closedAt = null)
    {
        var n = Interlocked.Increment(ref _issue);
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(new Issue
        {
            RepositoryId = repo.Id, CheckerKey = "readme", Code = $"readme.test{n}", Severity = severity,
            Title = $"Issue {n}", OpenedAt = openedAt, ClosedAt = closedAt,
        }));
    }

    private static JsonElement Row(JsonElement report, string name) =>
        report.GetProperty("repos").EnumerateArray().Single(r => r.GetProperty("name").GetString() == name);

    // ---- who may ask -------------------------------------------------------------------------------

    [Theory]
    [InlineData("/api/admin/reports")]
    [InlineData("/api/admin/reports/export.csv")]
    public async Task Guests_get_401_and_friends_get_403(string url)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, url, await Friend())).StatusCode);
    }

    [Theory]
    [InlineData("/api/admin/reports")]
    [InlineData("/api/admin/reports/export.csv")]
    public async Task Responses_are_never_cached(string url)
    {
        var response = await Send(HttpMethod.Get, url, Admin);

        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    // ---- the week ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_default_report_is_the_current_week_and_is_not_finished()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports");
        var period = report.GetProperty("period");

        Assert.Equal("Week", period.GetProperty("kind").GetString());
        Assert.Equal(At(9, 14, 0), period.GetProperty("start").GetDateTimeOffset());
        Assert.Equal(At(9, 21, 0), period.GetProperty("end").GetDateTimeOffset());
        Assert.False(period.GetProperty("isComplete").GetBoolean());
        Assert.Equal("2026-09-07", report.GetProperty("previousStart").GetString());
        Assert.Equal(JsonValueKind.Null, report.GetProperty("nextStart").ValueKind); // next week has not begun
    }

    [Fact]
    public async Task The_week_compares_each_score_with_the_scan_before_the_week_began()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports?period=week&date=2026-09-16");

        var alpha = Row(report, "alpha");
        Assert.Equal(75, alpha.GetProperty("score").GetInt32());
        Assert.Equal(60, alpha.GetProperty("previousScore").GetInt32());
        Assert.Equal(15, alpha.GetProperty("change").GetInt32());
        Assert.Equal("Passing", alpha.GetProperty("status").GetString());
        Assert.Equal("Public", alpha.GetProperty("audience").GetString());

        Assert.Equal(-10, Row(report, "bravo").GetProperty("change").GetInt32());
        Assert.Equal(0, Row(report, "charlie").GetProperty("change").GetInt32());
        Assert.Equal("Warning", Row(report, "charlie").GetProperty("status").GetString());
    }

    [Fact]
    public async Task The_average_is_taken_over_scanned_repos_and_compared_with_the_start_of_the_week()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports");

        Assert.Equal(65, report.GetProperty("averageScore").GetInt32()); // (75 + 70 + 50) / 3
        Assert.Equal(63, report.GetProperty("previousAverageScore").GetInt32()); // (60 + 80 + 50) / 3 = 63.3
        Assert.Equal(2, report.GetProperty("averageChange").GetInt32());
    }

    [Fact]
    public async Task Movers_are_listed_by_size_and_leave_out_repos_that_did_not_change()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports");

        Assert.Equal(["alpha"], Names(report.GetProperty("improved")));
        Assert.Equal(["bravo"], Names(report.GetProperty("declined")));
        Assert.Equal(15, report.GetProperty("improved")[0].GetProperty("change").GetInt32());
        Assert.Equal(70, report.GetProperty("declined")[0].GetProperty("score").GetInt32());
    }

    [Fact]
    public async Task Issues_count_what_opened_and_closed_in_the_week_and_what_is_open_at_its_end()
    {
        await Seed();

        var issues = (await GetJson("/api/admin/reports")).GetProperty("issues");

        Assert.Equal(1, issues.GetProperty("opened").GetInt32()); // #2 only; #1 opened last week
        Assert.Equal(1, issues.GetProperty("closed").GetInt32()); // #1; #4 closed in early September
        Assert.Equal(2, issues.GetProperty("openAtEnd").GetInt32()); // #2 and #3
        Assert.Equal(1, issues.GetProperty("criticalAtEnd").GetInt32()); // #2
    }

    [Fact]
    public async Task Untracked_repos_never_appear_and_a_repo_without_scans_is_listed_as_not_scanned()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports");

        Assert.Equal(["alpha", "bravo", "charlie", "echo"], Names(report.GetProperty("repos"))); // best score first, unscored last
        Assert.DoesNotContain("delta", Names(report.GetProperty("repos")));

        var echo = Row(report, "echo");
        Assert.Equal(JsonValueKind.Null, echo.GetProperty("score").ValueKind);
        Assert.Equal(JsonValueKind.Null, echo.GetProperty("status").ValueKind);
        Assert.Equal(JsonValueKind.Null, echo.GetProperty("change").ValueKind);

        var distribution = report.GetProperty("distribution");
        Assert.Equal(2, distribution.GetProperty("passing").GetInt32());
        Assert.Equal(1, distribution.GetProperty("warning").GetInt32());
        Assert.Equal(0, distribution.GetProperty("critical").GetInt32());
        Assert.Equal(1, distribution.GetProperty("notScanned").GetInt32());
    }

    [Fact]
    public async Task Each_repo_row_carries_its_own_open_issue_counts()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports");

        Assert.Equal(0, Row(report, "alpha").GetProperty("openIssues").GetInt32());
        Assert.Equal(1, Row(report, "bravo").GetProperty("openIssues").GetInt32());
        Assert.Equal(1, Row(report, "bravo").GetProperty("criticalIssues").GetInt32());
        Assert.Equal(1, Row(report, "charlie").GetProperty("openIssues").GetInt32());
        Assert.Equal(0, Row(report, "charlie").GetProperty("criticalIssues").GetInt32());
    }

    [Fact]
    public async Task A_failed_scan_does_not_count_as_a_scan_in_the_period()
    {
        await Seed();

        Assert.Equal(1, (await GetJson("/api/admin/reports")).GetProperty("scansCompleted").GetInt32());
    }

    [Fact]
    public async Task A_period_includes_its_first_instant_and_excludes_its_last()
    {
        var zulu = await Repo("zulu");
        await Completed(new DateTimeOffset(2026, 9, 13, 23, 59, 59, TimeSpan.Zero), (zulu, 40));
        await Completed(At(9, 14, 0), (zulu, 60)); // exactly Monday 00:00: inside this week
        await Completed(At(9, 21, 0), (zulu, 90)); // exactly next Monday 00:00: next week

        await IssueOn(zulu, Severity.Critical, At(9, 1), At(9, 14, 0)); // closed the instant the week began: closed this week
        await IssueOn(zulu, Severity.Warning, At(9, 21, 0)); // opened the instant the week ended: next week's
        await IssueOn(zulu, Severity.Info, At(9, 2), At(9, 21, 0)); // closed the instant the week ended: still open at its end

        var report = await GetJson("/api/admin/reports?date=2026-09-16");

        var row = Row(report, "zulu");
        Assert.Equal(60, row.GetProperty("score").GetInt32());
        Assert.Equal(40, row.GetProperty("previousScore").GetInt32());
        Assert.Equal(1, report.GetProperty("scansCompleted").GetInt32());

        var issues = report.GetProperty("issues");
        Assert.Equal(0, issues.GetProperty("opened").GetInt32());
        Assert.Equal(1, issues.GetProperty("closed").GetInt32());
        Assert.Equal(1, issues.GetProperty("openAtEnd").GetInt32());
        Assert.Equal(0, issues.GetProperty("criticalAtEnd").GetInt32());
    }

    [Fact]
    public async Task An_average_that_lands_on_a_half_rounds_up()
    {
        await Completed(At(9, 14), (await Repo("one"), 70), (await Repo("two"), 75)); // 72.5

        Assert.Equal(73, (await GetJson("/api/admin/reports")).GetProperty("averageScore").GetInt32());
    }

    // ---- other periods -----------------------------------------------------------------------------

    [Fact]
    public async Task An_earlier_week_only_sees_what_was_true_by_its_end()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports?date=2026-09-08");

        Assert.True(report.GetProperty("period").GetProperty("isComplete").GetBoolean());
        Assert.Equal("2026-09-14", report.GetProperty("nextStart").GetString());
        Assert.Equal("2026-08-31", report.GetProperty("previousStart").GetString());

        Assert.Equal(60, Row(report, "alpha").GetProperty("score").GetInt32()); // the 14 Sep scan had not happened yet
        Assert.Equal(10, Row(report, "alpha").GetProperty("change").GetInt32()); // against 20 Aug
        Assert.Equal(30, Row(report, "bravo").GetProperty("change").GetInt32());
        Assert.Equal(63, report.GetProperty("averageScore").GetInt32());
        Assert.Equal(50, report.GetProperty("previousAverageScore").GetInt32());
        Assert.Equal(13, report.GetProperty("averageChange").GetInt32());
        Assert.Equal(1, report.GetProperty("scansCompleted").GetInt32());

        // #1 opened in this week and was still open when it ended (closed on the 15th); #2 had not been opened.
        var issues = report.GetProperty("issues");
        Assert.Equal(1, issues.GetProperty("opened").GetInt32());
        Assert.Equal(0, issues.GetProperty("closed").GetInt32());
        Assert.Equal(2, issues.GetProperty("openAtEnd").GetInt32()); // #1 and #3
        Assert.Equal(1, issues.GetProperty("criticalAtEnd").GetInt32());
    }

    [Fact]
    public async Task A_week_before_any_scan_has_no_scores_and_no_averages()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports?date=2026-06-01");

        Assert.Equal(JsonValueKind.Null, report.GetProperty("averageScore").ValueKind);
        Assert.Equal(JsonValueKind.Null, report.GetProperty("averageChange").ValueKind);
        Assert.Equal(4, report.GetProperty("distribution").GetProperty("notScanned").GetInt32());
        Assert.Empty(report.GetProperty("improved").EnumerateArray());
    }

    [Fact]
    public async Task The_month_covers_all_of_september()
    {
        await Seed();

        var report = await GetJson("/api/admin/reports?period=month");
        var period = report.GetProperty("period");

        Assert.Equal("Month", period.GetProperty("kind").GetString());
        Assert.Equal(At(9, 1, 0), period.GetProperty("start").GetDateTimeOffset());
        Assert.Equal(At(10, 1, 0), period.GetProperty("end").GetDateTimeOffset());
        Assert.Equal("2026-08-01", report.GetProperty("previousStart").GetString());

        Assert.Equal(2, report.GetProperty("scansCompleted").GetInt32()); // 7 and 14 Sep
        Assert.Equal(25, Row(report, "alpha").GetProperty("change").GetInt32()); // 75 against 50 on 20 Aug
        Assert.Equal(20, Row(report, "bravo").GetProperty("change").GetInt32());
        Assert.Equal(15, report.GetProperty("averageChange").GetInt32()); // 65 against 50

        Assert.Equal(["alpha", "bravo"], Names(report.GetProperty("improved")));
        Assert.Empty(report.GetProperty("declined").EnumerateArray());

        var issues = report.GetProperty("issues");
        Assert.Equal(4, issues.GetProperty("opened").GetInt32()); // #1 to #4
        Assert.Equal(2, issues.GetProperty("closed").GetInt32()); // #1 and #4
        Assert.Equal(2, issues.GetProperty("openAtEnd").GetInt32());
    }

    [Fact]
    public async Task An_empty_database_gives_an_empty_report_not_an_error()
    {
        var report = await GetJson("/api/admin/reports?period=month");

        Assert.Empty(report.GetProperty("repos").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, report.GetProperty("averageScore").ValueKind);
        Assert.Equal(0, report.GetProperty("issues").GetProperty("openAtEnd").GetInt32());
    }

    // ---- nonsense input ----------------------------------------------------------------------------

    [Theory]
    [InlineData("period=quarter")]
    [InlineData("period=5")] // a number that is not a period must not quietly become one
    [InlineData("date=not-a-date")]
    [InlineData("date=2019-12-31")]
    [InlineData("date=2026-09-28")] // next week has not started
    [InlineData("period=month&date=2026-10-01")]
    public async Task Nonsense_is_a_400_problem_never_a_500(string query)
    {
        foreach (var url in new[] { $"/api/admin/reports?{query}", $"/api/admin/reports/export.csv?{query}" })
        {
            var response = await Send(HttpMethod.Get, url, Admin);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Theory]
    [InlineData("period=week&date=2026-09-20")] // the last day of the current week
    [InlineData("period=month&date=2026-09-30")]
    [InlineData("date=2020-01-01")]
    public async Task Days_inside_a_period_that_has_started_are_accepted(string query)
    {
        var response = await Send(HttpMethod.Get, $"/api/admin/reports?{query}", Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- CSV ---------------------------------------------------------------------------------------

    [Fact]
    public async Task The_csv_is_a_download_named_after_the_period()
    {
        await Seed();

        var response = await Send(HttpMethod.Get, "/api/admin/reports/export.csv?period=week&date=2026-09-16", Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("repohealth-week-2026-09-14.csv", response.Content.Headers.ContentDisposition?.FileName);
    }

    [Fact]
    public async Task The_csv_has_a_row_per_tracked_repo_matching_the_report()
    {
        await Seed();

        var bytes = await (await Send(HttpMethod.Get, "/api/admin/reports/export.csv", Admin)).Content.ReadAsByteArrayAsync();
        var lines = new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Repository,Visibility,Status,Score,Previous score,Change,Open issues,Critical issues,Last scanned", lines[0]);
        Assert.Equal(5, lines.Length);
        Assert.Equal("alpha,Public,Passing,75,60,15,0,0,2026-09-14T08:00:00Z", lines[1]);
        Assert.Equal("bravo,Friends,Passing,70,80,-10,1,1,2026-09-14T08:00:00Z", lines[2]);
        Assert.Equal("charlie,Hidden,Warning,50,50,0,1,0,2026-09-14T08:00:00Z", lines[3]);
        Assert.Equal("echo,Hidden,,,,,0,0,", lines[4]);
    }
}

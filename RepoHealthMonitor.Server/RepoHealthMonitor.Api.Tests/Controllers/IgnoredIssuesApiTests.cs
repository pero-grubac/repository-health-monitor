using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

/// <summary>
/// Ignoring an issue, and the issues of a repository that is not scanned. Both take issues out of every list and count
/// without deleting or closing them, so they can come back, and neither may make "fixed" numbers look better than they are.
/// </summary>
public class IgnoredIssuesApiTests : AdminApiTestBase
{
    private static int _code;

    private async Task<Issue> IssueOn(Repository repo, Severity severity = Severity.Critical, bool closed = false, bool ignored = false,
        string checkKey = "readme")
    {
        var n = Interlocked.Increment(ref _code);
        var issue = new Issue
        {
            RepositoryId = repo.Id, CheckerKey = checkKey, Code = $"{checkKey}.test{n}", Severity = severity, Title = $"Problem {n}",
            OpenedAt = Now.AddDays(-3), ClosedAt = closed ? Now.AddDays(-1) : null, IgnoredAt = ignored ? Now.AddDays(-2) : null,
        };
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(issue));
        return issue;
    }

    private Task<HttpResponseMessage> Ignore(int id, bool ignored = true) => Put($"/api/admin/issues/{id}/ignored", new { ignored });

    private async Task<JsonElement> List(string query = "") => await GetJson($"/api/admin/issues{query}");

    private async Task<HashSet<int>> Ids(string query = "") =>
        (await List(query)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToHashSet();

    private async Task<JsonElement> Summary() => (await List()).GetProperty("summary");

    private async Task Track(Repository repo, bool tracked)
    {
        var response = await Put($"/api/admin/repos/{repo.Id}/visibility", new { isTracked = tracked });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- the endpoint ------------------------------------------------------------------------------

    [Fact]
    public async Task Only_the_admin_may_ignore_and_the_csrf_header_is_required()
    {
        var issue = await IssueOn(await Repo("r", 50));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Put, $"/api/admin/issues/{issue.Id}/ignored", json: new { ignored = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, $"/api/admin/issues/{issue.Id}/ignored", await Friend(), new { ignored = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, $"/api/admin/issues/{issue.Id}/ignored", Admin, new { ignored = true }, csrf: false)).StatusCode);
        Assert.Contains(issue.Id, await Ids()); // still there
    }

    [Fact]
    public async Task A_request_that_does_not_say_which_way_is_refused_so_it_can_never_un_ignore_by_accident()
    {
        var issue = await IssueOn(await Repo("r", 50), ignored: true);

        var response = await Put($"/api/admin/issues/{issue.Id}/ignored", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(issue.Id, await Ids("?state=ignored")); // unchanged
    }

    [Fact]
    public async Task Ignoring_takes_an_issue_out_of_the_open_list_and_the_counts_and_puts_it_under_ignored()
    {
        var repo = await Repo("r", 50);
        var critical = await IssueOn(repo, Severity.Critical);
        var warning = await IssueOn(repo, Severity.Warning);
        var before = await Summary();
        Assert.Equal(2, before.GetProperty("open").GetInt32());

        var response = await Ignore(critical.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(JsonValueKind.Null, dto.GetProperty("ignoredAt").ValueKind);
        Assert.Equal([warning.Id], await Ids()); // the default view is the open, not ignored ones
        Assert.Equal([critical.Id], await Ids("?state=ignored"));

        var summary = await Summary();
        Assert.Equal(1, summary.GetProperty("open").GetInt32());
        Assert.Equal(0, summary.GetProperty("critical").GetInt32());
        Assert.Equal(1, summary.GetProperty("warning").GetInt32());
        Assert.Equal(1, summary.GetProperty("ignored").GetInt32());
    }

    [Fact]
    public async Task Ignoring_twice_keeps_the_first_time_and_stopping_restores_the_issue_everywhere()
    {
        var issue = await IssueOn(await Repo("r", 50));
        var first = (await (await Ignore(issue.Id)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ignoredAt").GetDateTimeOffset();
        Factory.Clock.Advance(TimeSpan.FromHours(5));

        var second = (await (await Ignore(issue.Id)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ignoredAt").GetDateTimeOffset();

        Assert.Equal(first, second);

        var restored = await Ignore(issue.Id, ignored: false);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await restored.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ignoredAt").ValueKind);
        Assert.Contains(issue.Id, await Ids());
        Assert.Equal(0, (await Summary()).GetProperty("ignored").GetInt32());
        Assert.Equal(1, (await Summary()).GetProperty("open").GetInt32());
    }

    [Fact]
    public async Task Stopping_ignoring_an_issue_that_was_not_ignored_changes_nothing()
    {
        var issue = await IssueOn(await Repo("r", 50));

        Assert.Equal(HttpStatusCode.OK, (await Ignore(issue.Id, ignored: false)).StatusCode);
        Assert.Contains(issue.Id, await Ids());
    }

    [Fact]
    public async Task A_fixed_issue_cannot_be_ignored_and_an_unknown_one_is_404()
    {
        var fixedIssue = await IssueOn(await Repo("r", 90), closed: true);

        Assert.Equal(HttpStatusCode.Conflict, (await Ignore(fixedIssue.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Ignore(9999)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Ignore(9999, ignored: false)).StatusCode);
    }

    [Fact]
    public async Task All_shows_everything_and_fixed_still_shows_only_fixed()
    {
        var repo = await Repo("r", 50);
        var open = await IssueOn(repo);
        var ignored = await IssueOn(repo, ignored: true);
        var fixedIssue = await IssueOn(repo, closed: true);

        Assert.Equal([open.Id, ignored.Id, fixedIssue.Id], (await Ids("?state=all")).Order());
        Assert.Equal([fixedIssue.Id], await Ids("?state=closed"));
        Assert.Equal([open.Id], await Ids("?state=open"));
    }

    [Fact]
    public async Task An_issue_that_is_ignored_and_then_fixed_is_a_fixed_issue_not_an_ignored_one()
    {
        var repo = await Repo("r", 50);
        var issue = await IssueOn(repo, ignored: true);
        await Factory.SeedAsync(async db => (await db.Issues.FindAsync(issue.Id))!.ClosedAt = Now);

        Assert.Empty(await Ids("?state=ignored"));
        Assert.Contains(issue.Id, await Ids("?state=closed"));
        Assert.Equal(0, (await Summary()).GetProperty("ignored").GetInt32());
    }

    [Fact]
    public async Task An_ignored_issue_is_not_offered_for_suggested_fixes_or_github()
    {
        var issue = await IssueOn(await Repo("r", 50), ignored: true);

        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Get, $"/api/admin/issues/{issue.Id}/github/draft", Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"/api/admin/issues/{issue.Id}/github", Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Get, $"/api/admin/issues/{issue.Id}/fix", Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"/api/admin/issues/{issue.Id}/fix/pull-request", Admin)).StatusCode);
        Assert.Empty(Factory.GitHubIssues.Created);
        Assert.Empty(Factory.GitHubFixes.Opened);
        var listed = (await List("?state=ignored")).GetProperty("items")[0];
        Assert.False(listed.GetProperty("fixAvailable").GetBoolean());
    }

    [Fact]
    public async Task A_fixable_ignored_issue_is_still_refused_even_though_a_pull_request_would_otherwise_open()
    {
        // A real, fixable problem on a repository GitHub can describe: without the ignore rule, this would open a pull request.
        var repo = await Repo("demo", 50);
        Factory.GitHub.Repos.Add(FakeGitHubClient.Info(repo.GitHubId, "demo"));
        Factory.GitHub.Data["demo"] = new RepositoryData { Name = "demo", FilePaths = ["demo.sln"] };
        var issue = new Issue { RepositoryId = repo.Id, CheckerKey = "readme", Code = "readme.missing", Severity = Severity.Critical, Title = "No README", OpenedAt = Now, IgnoredAt = Now };
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(issue));

        var open = await Send(HttpMethod.Post, $"/api/admin/issues/{issue.Id}/fix/pull-request", Admin);

        Assert.Equal(HttpStatusCode.Conflict, open.StatusCode);
        Assert.Contains("ignored", (await open.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Empty(Factory.GitHubFixes.Opened);

        // And once the admin stops ignoring it, the very same request goes through.
        await Ignore(issue.Id, ignored: false);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/admin/issues/{issue.Id}/fix/pull-request", Admin)).StatusCode);
        Assert.Single(Factory.GitHubFixes.Opened);
    }

    // ---- ignored issues are out of every count -----------------------------------------------------

    [Fact]
    public async Task Ignored_issues_do_not_count_in_the_repository_lists_or_the_dashboard()
    {
        var repo = await Repo("r", 50, audience: Audience.Friends);
        await IssueOn(repo);
        await IssueOn(repo, ignored: true);

        var repos = await GetJson("/api/admin/repos");
        Assert.Equal(1, repos.GetProperty("repos")[0].GetProperty("openIssues").GetInt32());
        Assert.Equal(1, repos.GetProperty("summary").GetProperty("openIssues").GetInt32());

        var detail = await GetJson($"/api/admin/repos/{repo.Id}");
        Assert.Single(detail.GetProperty("openIssues").EnumerateArray());
    }

    [Fact]
    public async Task Friends_do_not_see_ignored_issues_either()
    {
        var repo = await Repo("r", 50, audience: Audience.Friends);
        await IssueOn(repo);
        await IssueOn(repo, ignored: true);
        var session = await Friend();

        var list = await (await Send(HttpMethod.Get, "/api/friend/repos", session)).Content.ReadFromJsonAsync<JsonElement>();
        var detail = await (await Send(HttpMethod.Get, $"/api/friend/repos/{repo.Id}", session)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, list.GetProperty("repos")[0].GetProperty("openIssues").GetInt32());
        Assert.Single(detail.GetProperty("openIssues").EnumerateArray());
        Assert.DoesNotContain("ignoredAt", await (await Send(HttpMethod.Get, "/api/friend/repos", session)).Content.ReadAsStringAsync()); // a friend never learns about ignoring
    }

    [Fact]
    public async Task A_report_leaves_out_what_was_ignored_by_the_end_of_its_period_but_not_what_was_ignored_later()
    {
        Factory.Clock.Now = new DateTimeOffset(2026, 9, 16, 12, 0, 0, TimeSpan.Zero); // Wednesday, in the week of 14 September
        var repo = await Repo("r", 50);
        await Factory.SeedAsync(async db =>
        {
            var run = new ScanRun { TriggerType = TriggerType.Scheduled, Status = ScanStatus.Completed, StartedAt = new DateTimeOffset(2026, 9, 14, 8, 0, 0, TimeSpan.Zero) };
            db.ScanRuns.Add(run);
            db.ScanResults.Add(new ScanResult { ScanRun = run, RepositoryId = repo.Id, HealthScore = 50, ScannedAt = run.StartedAt });
            await Task.CompletedTask;
        });
        var opened = new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero);
        await Factory.SeedAsync(async db =>
        {
            db.Issues.Add(new Issue { RepositoryId = repo.Id, CheckerKey = "readme", Code = "a", Severity = Severity.Critical, Title = "kept", OpenedAt = opened });
            db.Issues.Add(new Issue { RepositoryId = repo.Id, CheckerKey = "readme", Code = "b", Severity = Severity.Critical, Title = "ignored during the week", OpenedAt = opened, IgnoredAt = new DateTimeOffset(2026, 9, 15, 8, 0, 0, TimeSpan.Zero) });
            await Task.CompletedTask;
        });

        var thisWeek = await GetJson("/api/admin/reports?date=2026-09-16"); // both ignored-in-the-future and not: the week is not over
        Assert.Equal(1, thisWeek.GetProperty("issues").GetProperty("openAtEnd").GetInt32());

        // Looking back at the week before, when the second issue was open and not yet ignored.
        var lastWeek = await GetJson("/api/admin/reports?date=2026-09-08");
        Assert.Equal(2, lastWeek.GetProperty("issues").GetProperty("openAtEnd").GetInt32());
    }

    // ---- a scan does not undo the choice -----------------------------------------------------------

    [Fact]
    public async Task A_rescan_neither_reopens_nor_duplicates_an_ignored_issue()
    {
        Factory.GitHub.Add(1, "demo", new RepositoryData { Name = "demo", FilePaths = [] });
        await ScanAndWait();
        var issues = await Ids("?state=open");
        Assert.NotEmpty(issues);
        var chosen = issues.First();
        Assert.Equal(HttpStatusCode.OK, (await Ignore(chosen)).StatusCode);

        await ScanAndWait();
        await ScanAndWait();

        var all = await Ids("?state=all");
        Assert.Equal(issues.Order(), all.Order()); // the same issues: nothing new was opened for the problem that is ignored
        Assert.Contains(chosen, await Ids("?state=ignored"));
        Assert.DoesNotContain(chosen, await Ids("?state=open"));
    }

    [Fact]
    public async Task An_ignored_issue_whose_check_passes_later_is_closed_like_any_other()
    {
        Factory.GitHub.Add(1, "demo", new RepositoryData { Name = "demo", FilePaths = [] });
        await ScanAndWait();
        var everything = (await List("?state=open")).GetProperty("items").EnumerateArray().ToList();
        var readme = everything.First(i => i.GetProperty("checkKey").GetString() == "readme").GetProperty("id").GetInt32();
        await Ignore(readme);

        Factory.GitHub.Data["demo"] = GoodData("demo"); // the README problem is fixed
        await ScanAndWait();

        Assert.Contains(readme, await Ids("?state=closed"));
        Assert.Equal(0, (await Summary()).GetProperty("ignored").GetInt32());
    }

    // ---- issues of a repository that is not scanned ------------------------------------------------

    [Fact]
    public async Task Turning_scanning_off_takes_the_repositorys_issues_out_of_the_lists_and_counts()
    {
        var kept = await Repo("kept", 50);
        var demo = await Repo("demo", 50);
        var keptIssue = await IssueOn(kept);
        await IssueOn(demo, Severity.Critical);
        await IssueOn(demo, Severity.Warning);
        Assert.Equal(3, (await Summary()).GetProperty("open").GetInt32());

        await Track(demo, false);

        Assert.Equal([keptIssue.Id], await Ids());
        Assert.Equal([keptIssue.Id], await Ids("?state=all"));
        var summary = await Summary();
        Assert.Equal(1, summary.GetProperty("open").GetInt32());
        Assert.Equal(1, summary.GetProperty("critical").GetInt32()); // the kept repository's own
        Assert.Equal(0, summary.GetProperty("warning").GetInt32()); // the excluded repository's warning is gone
    }

    [Fact]
    public async Task The_issues_are_hidden_not_closed_so_nothing_is_lost_and_fixed_does_not_grow()
    {
        var repo = await Repo("demo", 50);
        var one = await IssueOn(repo);
        var two = await IssueOn(repo, Severity.Warning);
        var fixedBefore = (await Summary()).GetProperty("closedLast30Days").GetInt32();

        await Track(repo, false);
        Assert.Empty(await Ids("?state=closed"));
        Assert.Equal(fixedBefore, (await Summary()).GetProperty("closedLast30Days").GetInt32());

        await Track(repo, true); // scanning is turned back on

        Assert.Equal([one.Id, two.Id], (await Ids()).Order()); // the same issues, still open
        Assert.Equal(2, (await Summary()).GetProperty("open").GetInt32());
    }

    [Fact]
    public async Task Asking_for_that_repository_still_lists_its_issues_and_says_it_is_not_scanned()
    {
        var repo = await Repo("demo", 50, tracked: false);
        var issue = await IssueOn(repo);

        var items = (await List($"?repoId={repo.Id}")).GetProperty("items").EnumerateArray().ToList();

        Assert.Equal([issue.Id], items.Select(i => i.GetProperty("id").GetInt32()));
        Assert.False(items[0].GetProperty("repositoryTracked").GetBoolean());
        Assert.Empty(await Ids()); // but never in the general list
    }

    [Fact]
    public async Task A_repository_that_is_not_scanned_shows_no_open_issues_anywhere_else_either()
    {
        var repo = await Repo("demo", 50, audience: Audience.Public);
        await IssueOn(repo);
        await IssueOn(repo, Severity.Warning);

        await Track(repo, false);

        var repos = await GetJson("/api/admin/repos");
        Assert.Equal(0, repos.GetProperty("repos")[0].GetProperty("openIssues").GetInt32());
        Assert.Equal(0, repos.GetProperty("summary").GetProperty("openIssues").GetInt32());
        Assert.Empty((await GetJson($"/api/admin/repos/{repo.Id}")).GetProperty("openIssues").EnumerateArray());

        await Track(repo, true);
        Assert.Equal(2, (await GetJson($"/api/admin/repos/{repo.Id}")).GetProperty("openIssues").GetArrayLength());
    }

    [Fact]
    public async Task Analytics_count_only_the_issues_of_repositories_that_are_scanned()
    {
        var kept = await Repo("kept", 50);
        var demo = await Repo("demo", 50);
        await IssueOn(kept);
        await IssueOn(demo);
        await IssueOn(demo);

        await Track(demo, false);

        Assert.Equal(1, (await GetJson("/api/admin/analytics")).GetProperty("issuesOpened").GetInt32());
    }

    [Fact]
    public async Task Ignoring_and_not_scanning_work_together_and_come_back_independently()
    {
        var repo = await Repo("demo", 50);
        var ignored = await IssueOn(repo, ignored: true);
        var open = await IssueOn(repo);

        await Track(repo, false);
        await Track(repo, true);

        Assert.Equal([open.Id], await Ids()); // still ignored, and the other one is back
        Assert.Equal([ignored.Id], await Ids("?state=ignored"));
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

/// <summary>Creating real GitHub issues from the app's issues: once only, and only when set up.</summary>
public class GitHubIssuesApiTests : AdminApiTestBase
{
    private FakeGitHubIssueWriter Writer => Factory.GitHubIssues;

    private static string Url(int id) => $"/api/admin/issues/{id}/github";

    private Task<HttpResponseMessage> Create(int id) => Send(HttpMethod.Post, Url(id), Admin);

    private async Task<Issue> IssueOn(Repository repo, Severity severity = Severity.Critical, bool closed = false,
        string code = "readme.missing", string title = "README is missing")
    {
        var issue = new Issue
        {
            RepositoryId = repo.Id, CheckerKey = "readme", Code = code, Severity = severity, Title = title,
            OpenedAt = Now.AddDays(-3), ClosedAt = closed ? Now.AddDays(-1) : null,
        };
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(issue));
        return issue;
    }

    private async Task<JsonElement> ListedIssue(int id) =>
        (await GetJson("/api/admin/issues?state=all")).GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("id").GetInt32() == id);

    // ---- who may ask -------------------------------------------------------------------------------

    [Fact]
    public async Task Guests_get_401_and_friends_get_403_and_nothing_is_created()
    {
        var issue = await IssueOn(await Repo("r", 50));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, Url(issue.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, Url(issue.Id), await Friend())).StatusCode);
        Assert.Empty(Writer.Created);
    }

    [Fact]
    public async Task A_post_without_the_csrf_header_is_refused()
    {
        var issue = await IssueOn(await Repo("r", 50));

        var response = await Send(HttpMethod.Post, Url(issue.Id), Admin, csrf: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(Writer.Created);
    }

    // ---- creating ----------------------------------------------------------------------------------

    [Fact]
    public async Task It_creates_the_issue_on_the_right_repository_and_remembers_its_number()
    {
        var repo = await Repo("alpha", 50);
        var issue = await IssueOn(repo);

        var response = await Create(issue.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = Assert.Single(Writer.Created);
        Assert.Equal("alpha", created.Repository);
        Assert.Equal("README is missing", created.Title);

        var dto = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(101, dto.GetProperty("gitHubIssueNumber").GetInt32());
        Assert.Equal("https://github.com/pero-grubac/alpha/issues/101", dto.GetProperty("gitHubIssueUrl").GetString());

        var listed = await ListedIssue(issue.Id);
        Assert.Equal(101, listed.GetProperty("gitHubIssueNumber").GetInt32());
    }

    [Fact]
    public async Task The_body_carries_what_the_check_found_and_nothing_private_to_the_app()
    {
        var repo = await Repo("alpha", 73);
        var issue = await IssueOn(repo, Severity.Warning, code: "readme.too_short", title: "README is too short");
        await Factory.SeedAsync(async db =>
        {
            var run = new ScanRun { TriggerType = TriggerType.Manual, Status = ScanStatus.Completed, StartedAt = Now.AddDays(-1) };
            var result = new ScanResult { ScanRun = run, RepositoryId = repo.Id, HealthScore = 87, ScannedAt = Now.AddDays(-1) };
            result.CheckResults.Add(new CheckResult
            {
                CheckerKey = "readme", Code = "readme.too_short", Passed = false, Score = 5, MaxScore = 25, Severity = Severity.Warning,
                Message = "README has 60 characters, at least 200 are expected.",
            });
            db.ScanResults.Add(result);
            await Task.CompletedTask;
        });

        await Create(issue.Id);

        var body = Writer.Created.Single().Body;
        Assert.Contains("README has 60 characters, at least 200 are expected.", body);
        Assert.Contains("`readme.too_short`", body);
        Assert.Contains("**Severity:** Warning", body);
        Assert.Contains("RepoHealth Monitor", body);
        // The scores stay in the app: neither the stored one nor the scanned one, nor the word.
        Assert.DoesNotContain("73", body);
        Assert.DoesNotContain("87", body);
        Assert.DoesNotContain("score", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Asking_again_returns_the_same_issue_and_creates_nothing_more()
    {
        var issue = await IssueOn(await Repo("alpha", 50));

        var first = await (await Create(issue.Id)).Content.ReadFromJsonAsync<JsonElement>();
        var second = await Create(issue.Id);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(first.GetProperty("gitHubIssueNumber").GetInt32(),
            (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("gitHubIssueNumber").GetInt32());
        Assert.Single(Writer.Created);
    }

    [Fact]
    public async Task Two_requests_at_the_same_time_create_a_single_issue()
    {
        var issue = await IssueOn(await Repo("alpha", 50));
        Writer.Blocker = new TaskCompletionSource();

        var one = Create(issue.Id);
        var two = Create(issue.Id);
        await Task.Delay(300); // both are in flight, the first one held inside GitHub
        Writer.Blocker.SetResult();
        var responses = await Task.WhenAll(one, two);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(Writer.Created);
        var numbers = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("gitHubIssueNumber").GetInt32()));
        Assert.Single(numbers.Distinct());
    }

    [Fact]
    public async Task Each_issue_gets_its_own_github_issue()
    {
        var repo = await Repo("alpha", 50);
        var a = await IssueOn(repo, code: "readme.missing", title: "README is missing");
        var b = await IssueOn(repo, Severity.Info, code: "description.missing", title: "No description");

        var one = await (await Create(a.Id)).Content.ReadFromJsonAsync<JsonElement>();
        var two = await (await Create(b.Id)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.NotEqual(one.GetProperty("gitHubIssueNumber").GetInt32(), two.GetProperty("gitHubIssueNumber").GetInt32());
        Assert.Equal(2, Writer.Created.Count);
    }

    [Fact]
    public async Task A_private_repositorys_issue_is_created_like_any_other()
    {
        var issue = await IssueOn(await Repo("secret", 50, isPrivate: true));

        Assert.Equal(HttpStatusCode.OK, (await Create(issue.Id)).StatusCode);
        Assert.Equal("secret", Writer.Created.Single().Repository);
    }

    // ---- things that must not happen ---------------------------------------------------------------

    [Fact]
    public async Task An_issue_that_is_already_fixed_is_not_reported()
    {
        var issue = await IssueOn(await Repo("alpha", 90), closed: true);

        var response = await Create(issue.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(Writer.Created);
    }

    [Fact]
    public async Task An_unknown_issue_is_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Create(9999)).StatusCode);
        Assert.Empty(Writer.Created);
    }

    [Fact]
    public async Task Without_an_issues_token_it_is_refused_and_the_list_says_the_feature_is_off()
    {
        Writer.IsConfigured = false;
        var issue = await IssueOn(await Repo("alpha", 50));

        var response = await Create(issue.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("IssuesToken", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Empty(Writer.Created);
        Assert.False((await GetJson("/api/admin/issues")).GetProperty("canCreateOnGitHub").GetBoolean());
    }

    [Fact]
    public async Task With_an_issues_token_the_list_says_the_feature_is_on()
    {
        Assert.True((await GetJson("/api/admin/issues")).GetProperty("canCreateOnGitHub").GetBoolean());
    }

    [Fact]
    public async Task When_github_refuses_nothing_is_stored_and_a_retry_can_succeed()
    {
        var issue = await IssueOn(await Repo("alpha", 50));
        Writer.Failure = new GitHubIssueException("GitHub would not let the issues token create an issue in alpha.");

        var refused = await Create(issue.Id);

        Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);
        Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("issues token", problem.GetProperty("detail").GetString());
        Assert.Contains("Nothing was saved", problem.GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null, (await ListedIssue(issue.Id)).GetProperty("gitHubIssueNumber").ValueKind);

        Writer.Failure = null;
        Assert.Equal(HttpStatusCode.OK, (await Create(issue.Id)).StatusCode);
        Assert.Single(Writer.Created);
    }

    [Fact]
    public async Task The_error_never_reveals_more_than_the_writers_own_message()
    {
        var issue = await IssueOn(await Repo("alpha", 50));
        Writer.Failure = new GitHubIssueException("Could not reach GitHub.", new HttpRequestException("secret detail ghp_TOKEN"));

        var body = await (await Create(issue.Id)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("ghp_TOKEN", body);
        Assert.DoesNotContain("secret detail", body);
    }

    // ---- seeing and changing the text first --------------------------------------------------------

    private static string DraftUrl(int id) => $"/api/admin/issues/{id}/github/draft";

    private Task<HttpResponseMessage> Post(int id, object? json) => Send(HttpMethod.Post, Url(id), Admin, json);

    [Fact]
    public async Task The_draft_is_the_default_text_and_sends_nothing_to_github()
    {
        var issue = await IssueOn(await Repo("alpha", 50), Severity.Warning, code: "readme.too_short", title: "README is too short");

        var response = await Send(HttpMethod.Get, DraftUrl(issue.Id), Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var draft = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("README is too short", draft.GetProperty("title").GetString());
        Assert.Contains("`readme.too_short`", draft.GetProperty("body").GetString());
        Assert.Empty(Writer.Created);
        Assert.Equal(JsonValueKind.Null, (await ListedIssue(issue.Id)).GetProperty("gitHubIssueNumber").ValueKind);
    }

    [Fact]
    public async Task What_the_draft_shows_is_exactly_what_is_posted_when_nothing_is_changed()
    {
        var issue = await IssueOn(await Repo("alpha", 50));
        var draft = await (await Send(HttpMethod.Get, DraftUrl(issue.Id), Admin)).Content.ReadFromJsonAsync<JsonElement>();

        await Create(issue.Id);

        var posted = Writer.Created.Single();
        Assert.Equal(draft.GetProperty("title").GetString(), posted.Title);
        Assert.Equal(draft.GetProperty("body").GetString(), posted.Body);
    }

    [Fact]
    public async Task Posting_the_draft_back_unchanged_posts_the_default()
    {
        var issue = await IssueOn(await Repo("alpha", 50));
        var draft = await (await Send(HttpMethod.Get, DraftUrl(issue.Id), Admin)).Content.ReadFromJsonAsync<JsonElement>();

        await Post(issue.Id, new { title = draft.GetProperty("title").GetString(), body = draft.GetProperty("body").GetString() });

        var defaultBody = draft.GetProperty("body").GetString();
        Assert.Equal(defaultBody, Writer.Created.Single().Body);
    }

    [Fact]
    public async Task Text_the_admin_changed_is_posted_exactly_as_written()
    {
        var issue = await IssueOn(await Repo("alpha", 50));
        var draft = await (await Send(HttpMethod.Get, DraftUrl(issue.Id), Admin)).Content.ReadFromJsonAsync<JsonElement>();
        var body = draft.GetProperty("body").GetString() + "\n\nAlso: please add a build badge.\n\n- [ ] docs\n- [ ] tests";

        var response = await Post(issue.Id, new { title = "  Fix the README  ", body });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var posted = Writer.Created.Single();
        Assert.Equal("Fix the README", posted.Title); // the title is trimmed, nothing else is touched
        Assert.Equal(body, posted.Body);
        Assert.EndsWith("- [ ] tests", posted.Body);
    }

    [Fact]
    public async Task Only_a_changed_title_keeps_the_default_body_and_the_other_way_round()
    {
        var first = await IssueOn(await Repo("alpha", 50));
        var second = await IssueOn(await Repo("beta", 50), code: "license.missing", title: "No LICENSE file found");
        var defaultBody = (await (await Send(HttpMethod.Get, DraftUrl(first.Id), Admin)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("body").GetString();

        await Post(first.Id, new { title = "My own title" });
        await Post(second.Id, new { body = "Only my words." });

        Assert.Equal(("My own title", defaultBody), (Writer.Created[0].Title, Writer.Created[0].Body));
        Assert.Equal(("No LICENSE file found", "Only my words."), (Writer.Created[1].Title, Writer.Created[1].Body));
    }

    [Fact]
    public async Task An_empty_body_is_posted_as_empty_and_is_not_replaced_by_the_default()
    {
        var issue = await IssueOn(await Repo("alpha", 50));

        await Post(issue.Id, new { body = "" });

        Assert.Equal("", Writer.Created.Single().Body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_title_is_refused_and_nothing_is_posted(string title)
    {
        var issue = await IssueOn(await Repo("alpha", 50));

        var response = await Post(issue.Id, new { title });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Writer.Created);
        Assert.Equal(JsonValueKind.Null, (await ListedIssue(issue.Id)).GetProperty("gitHubIssueNumber").ValueKind);
    }

    [Fact]
    public async Task Text_longer_than_githubs_limits_is_refused_and_text_at_the_limit_is_not()
    {
        var issue = await IssueOn(await Repo("alpha", 50));

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(issue.Id, new { title = new string('t', 257) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(issue.Id, new { body = new string('b', 65537) })).StatusCode);
        Assert.Empty(Writer.Created);

        Assert.Equal(HttpStatusCode.OK, (await Post(issue.Id, new { title = new string('t', 256), body = new string('b', 65536) })).StatusCode);
        Assert.Equal(256, Writer.Created.Single().Title.Length);
        Assert.Equal(65536, Writer.Created.Single().Body.Length);
    }

    [Fact]
    public async Task Changed_text_is_still_posted_only_once()
    {
        var issue = await IssueOn(await Repo("alpha", 50));

        await Post(issue.Id, new { title = "First wording" });
        var again = await Post(issue.Id, new { title = "Second wording" });

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Single(Writer.Created);
        Assert.Equal("First wording", Writer.Created[0].Title);
    }

    [Fact]
    public async Task The_draft_is_refused_for_the_same_reasons_as_creating()
    {
        var fixedIssue = await IssueOn(await Repo("done", 90), closed: true);
        var created = await IssueOn(await Repo("twice", 50));
        await Create(created.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, DraftUrl(9999), Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Get, DraftUrl(fixedIssue.Id), Admin)).StatusCode);

        var already = await Send(HttpMethod.Get, DraftUrl(created.Id), Admin);
        Assert.Equal(HttpStatusCode.Conflict, already.StatusCode);
        Assert.Contains("#101", (await already.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());

        Writer.IsConfigured = false;
        var open = await IssueOn(await Repo("open", 50));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, DraftUrl(open.Id), Admin)).StatusCode);
    }

    [Fact]
    public async Task The_draft_is_for_the_admin_only()
    {
        var issue = await IssueOn(await Repo("alpha", 50));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, DraftUrl(issue.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, DraftUrl(issue.Id), await Friend())).StatusCode);
    }

    // ---- the writer itself -------------------------------------------------------------------------

    [Fact]
    public void The_real_writer_is_off_without_a_token_and_on_with_one()
    {
        static OctokitGitHubIssueWriter Writer(string? token) =>
            new(Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Username = "pero-grubac", IssuesToken = token }));

        Assert.False(Writer(null).IsConfigured);
        Assert.False(Writer("   ").IsConfigured);
        Assert.True(Writer("github_pat_example").IsConfigured);
    }

    [Fact]
    public async Task The_real_writer_refuses_to_run_without_a_token()
    {
        var writer = new OctokitGitHubIssueWriter(Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Username = "u" }));

        await Assert.ThrowsAsync<GitHubIssueException>(() => writer.CreateAsync("r", "t", "b"));
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

/// <summary>
/// Suggested fixes: seeing them, having them in the GitHub issue text, and opening them as draft pull requests.
/// GitHub is faked on both sides (reading the repository, writing the pull request), so nothing leaves the test.
/// </summary>
public class FixApiTests : AdminApiTestBase
{
    private FakeGitHubFixWriter Writer => Factory.GitHubFixes;

    private static string FixUrl(int id) => $"/api/admin/issues/{id}/fix";
    private static string PullUrl(int id) => $"/api/admin/issues/{id}/fix/pull-request";

    private const string LongReadme = "# demo\n\nA project described in a sentence that is long enough to count. Some more text so the README is not short at all, really.\n";

    /// <summary>A tracked repository whose GitHub side is scripted, with an open issue of the given kind.</summary>
    private async Task<Issue> Problem(string checkKey, string code, RepositoryData data, string name = "alpha",
        string language = "C#", string title = "Something is wrong", string? licenseSpdx = "MIT")
    {
        var repo = await Repo(name, 40);
        Factory.GitHub.Repos.Add(FakeGitHubClient.Info(repo.GitHubId, name) with { Language = language, LicenseSpdxId = licenseSpdx });
        Factory.GitHub.Data[name] = data with { Name = name, Language = language };

        var issue = new Issue
        {
            RepositoryId = repo.Id, CheckerKey = checkKey, Code = code, Severity = Severity.Critical, Title = title, OpenedAt = Now.AddDays(-2),
        };
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(issue));
        return issue;
    }

    private static RepositoryData NoReadme(params string[] files) =>
        new() { Name = "x", FilePaths = ["demo.sln", .. files] };

    private static RepositoryData WithReadme(string content, params string[] files) =>
        new() { Name = "x", ReadmeContent = content, FilePaths = ["demo.sln", "README.md", .. files] };

    private async Task<JsonElement> Preview(Issue issue)
    {
        var response = await Send(HttpMethod.Get, FixUrl(issue.Id), Admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private Task<HttpResponseMessage> OpenPr(int id, object? json = null) => Send(HttpMethod.Post, PullUrl(id), Admin, json);

    private async Task<JsonElement> ListedIssue(int id) =>
        (await GetJson("/api/admin/issues?state=all")).GetProperty("items").EnumerateArray().First(i => i.GetProperty("id").GetInt32() == id);

    // ---- who may ask -------------------------------------------------------------------------------

    [Fact]
    public async Task Guests_and_friends_are_turned_away_from_both_endpoints()
    {
        var issue = await Problem("readme", "readme.missing", NoReadme());

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, FixUrl(issue.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, FixUrl(issue.Id), await Friend())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, PullUrl(issue.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, PullUrl(issue.Id), await Friend())).StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task Opening_a_pull_request_without_the_csrf_header_is_refused()
    {
        var issue = await Problem("readme", "readme.missing", NoReadme());

        var response = await Send(HttpMethod.Post, PullUrl(issue.Id), Admin, csrf: false);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(Writer.Opened);
    }

    // ---- seeing the fix ----------------------------------------------------------------------------

    [Fact]
    public async Task The_preview_shows_the_exact_files_and_the_pull_request_text_and_sends_nothing()
    {
        var issue = await Problem("readme", "readme.missing", NoReadme(), title: "No README file found");

        var preview = await Preview(issue);

        Assert.True(preview.GetProperty("available").GetBoolean());
        var file = preview.GetProperty("files").EnumerateArray().Single();
        Assert.Equal("README.md", file.GetProperty("path").GetString());
        Assert.Equal("Create", file.GetProperty("action").GetString());
        Assert.Contains("## Installation", file.GetProperty("content").GetString());
        Assert.Contains("dotnet restore", file.GetProperty("content").GetString());

        var pr = preview.GetProperty("pullRequest");
        Assert.Equal("Fix: No README file found", pr.GetProperty("title").GetString());
        Assert.Equal("repohealth/fix-readme", pr.GetProperty("branch").GetString());
        Assert.Contains("draft", pr.GetProperty("body").GetString());

        Assert.True(preview.GetProperty("canOpenPullRequest").GetBoolean());
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task Looking_at_the_fix_needs_no_token_that_can_write()
    {
        Writer.IsConfigured = false;
        var issue = await Problem("readme", "readme.missing", NoReadme());

        var preview = await Preview(issue);

        Assert.Single(preview.GetProperty("files").EnumerateArray()); // the suggestion is still shown
        Assert.False(preview.GetProperty("canOpenPullRequest").GetBoolean());
    }

    [Theory]
    [InlineData("license", "license.missing", "Choosing a license")]
    [InlineData("tests", "tests.missing", "Tests depend")]
    [InlineData("activity", "activity.stale", "no file can do")]
    public async Task Problems_that_cannot_be_fixed_from_a_template_say_why_instead_of_guessing(string key, string code, string reason)
    {
        var issue = await Problem(key, code, NoReadme());

        var preview = await Preview(issue);

        Assert.False(preview.GetProperty("available").GetBoolean());
        Assert.Contains(reason, preview.GetProperty("reason").GetString());
        Assert.Empty(preview.GetProperty("files").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("pullRequest").ValueKind);
        Assert.False(preview.GetProperty("canOpenPullRequest").GetBoolean());
    }

    [Fact]
    public async Task A_missing_description_is_drawn_from_the_readme_and_is_text_to_copy_not_a_pull_request()
    {
        var issue = await Problem("description", "description.missing", WithReadme(LongReadme));

        var preview = await Preview(issue);

        Assert.Equal("A project described in a sentence that is long enough to count.", preview.GetProperty("suggestedDescription").GetString());
        Assert.Empty(preview.GetProperty("files").EnumerateArray());
        Assert.False(preview.GetProperty("canOpenPullRequest").GetBoolean());
    }

    [Fact]
    public async Task The_suggestion_follows_the_repository_as_it_is_now_not_as_it_was_when_scanned()
    {
        // The scan raised "README missing", but the README has since been written and is complete.
        var complete = LongReadme + "\n## Installation\nx\n\n## Usage\ny\n" + new string('z', 100);
        var issue = await Problem("readme", "readme.missing", WithReadme(complete));

        var preview = await Preview(issue);

        Assert.False(preview.GetProperty("available").GetBoolean());
        Assert.Empty(preview.GetProperty("files").EnumerateArray());
    }

    [Fact]
    public async Task The_rules_that_apply_to_the_repository_decide_which_sections_are_suggested()
    {
        var issue = await Problem("readme", "readme.missing", NoReadme());
        await Factory.SeedAsync(async db =>
        {
            db.RuleConfigs.Add(new RuleConfig { RepositoryId = issue.RepositoryId, RequiredReadmeSections = ["license"] });
            await Task.CompletedTask;
        });

        var content = (await Preview(issue)).GetProperty("files")[0].GetProperty("content").GetString();

        Assert.Contains("## License", content);
        Assert.DoesNotContain("## Installation", content);
    }

    [Fact]
    public async Task If_the_repository_cannot_be_read_the_preview_says_so_plainly()
    {
        var repo = await Repo("ghost", 40);
        var issue = new Issue { RepositoryId = repo.Id, CheckerKey = "readme", Code = "readme.missing", Severity = Severity.Critical, Title = "t", OpenedAt = Now };
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(issue)); // not known to the fake GitHub

        var response = await Send(HttpMethod.Get, FixUrl(issue.Id), Admin);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("ghost", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_fixed_issue_has_no_fix_and_an_unknown_one_is_404()
    {
        var fixedIssue = await Problem("readme", "readme.missing", NoReadme());
        await Factory.SeedAsync(async db => (await db.Issues.FindAsync(fixedIssue.Id))!.ClosedAt = Now);

        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Get, FixUrl(fixedIssue.Id), Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, FixUrl(9999), Admin)).StatusCode);
    }

    [Fact]
    public async Task The_issue_list_says_which_issues_have_a_suggestion_and_whether_pull_requests_can_be_opened()
    {
        var readme = await Problem("readme", "readme.missing", NoReadme(), name: "one");
        var license = await Problem("license", "license.missing", NoReadme(), name: "two");

        var list = await GetJson("/api/admin/issues");

        Assert.True(list.GetProperty("canOpenPullRequests").GetBoolean());
        Assert.True((await ListedIssue(readme.Id)).GetProperty("fixAvailable").GetBoolean());
        Assert.False((await ListedIssue(license.Id)).GetProperty("fixAvailable").GetBoolean());
        Writer.IsConfigured = false;
        Assert.False((await GetJson("/api/admin/issues")).GetProperty("canOpenPullRequests").GetBoolean());
    }

    // ---- the suggestion in the GitHub issue text ---------------------------------------------------

    private async Task<string> IssueDraftBody(Issue issue) =>
        (await (await Send(HttpMethod.Get, $"/api/admin/issues/{issue.Id}/github/draft", Admin)).Content.ReadFromJsonAsync<JsonElement>())
        .GetProperty("body").GetString()!;

    [Fact]
    public async Task The_github_issue_text_includes_the_suggested_fix_so_it_says_how_and_not_only_what()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript", title: "No .gitignore file found");

        var body = await IssueDraftBody(issue);

        Assert.Contains("## Suggested fix", body);
        Assert.Contains("**`.gitignore`** (a new file)", body);
        Assert.Contains("node_modules/", body);
        Assert.Contains("Made from templates", body);
        Assert.Contains("Opened from RepoHealth Monitor", body); // the footer still closes the text
        Assert.True(body.IndexOf("## Suggested fix", StringComparison.Ordinal) < body.IndexOf("Opened from RepoHealth Monitor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_suggestion_containing_code_blocks_cannot_break_out_of_its_own_fence()
    {
        var issue = await Problem("readme", "readme.missing", NoReadme(), title: "No README file found");

        var body = await IssueDraftBody(issue);

        // The README skeleton has ``` blocks inside, so the fence around it must be longer.
        Assert.Contains("````markdown\n# alpha", body);
        Assert.Contains("\n````\n", body);
    }

    [Fact]
    public async Task A_suggested_description_appears_in_the_issue_text()
    {
        var issue = await Problem("description", "description.missing", WithReadme(LongReadme));

        var body = await IssueDraftBody(issue);

        Assert.Contains("Suggested repository description", body);
        Assert.Contains("> A project described in a sentence that is long enough to count.", body);
    }

    [Fact]
    public async Task No_suggestion_section_appears_when_there_is_no_suggestion()
    {
        var issue = await Problem("license", "license.missing", NoReadme());

        Assert.DoesNotContain("Suggested fix", await IssueDraftBody(issue));
    }

    [Fact]
    public async Task If_github_cannot_be_read_the_issue_text_is_still_written_without_the_suggestion()
    {
        var repo = await Repo("ghost", 40);
        var issue = new Issue { RepositoryId = repo.Id, CheckerKey = "readme", Code = "readme.missing", Severity = Severity.Critical, Title = "No README file found", OpenedAt = Now };
        await Factory.SeedAsync(async db => await db.Issues.AddAsync(issue));

        var response = await Send(HttpMethod.Get, $"/api/admin/issues/{issue.Id}/github/draft", Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("body").GetString()!;
        Assert.Contains("**Check:**", body);
        Assert.DoesNotContain("Suggested fix", body);
    }

    [Fact]
    public async Task What_the_issue_draft_shows_is_still_what_is_posted_suggestion_included()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript", title: "No .gitignore file found");
        var draftBody = await IssueDraftBody(issue);

        var response = await Send(HttpMethod.Post, $"/api/admin/issues/{issue.Id}/github", Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(draftBody, Factory.GitHubIssues.Created.Single().Body);
    }

    // ---- opening the pull request ------------------------------------------------------------------

    [Fact]
    public async Task It_opens_a_draft_pull_request_with_the_previewed_files_and_remembers_it()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript", title: "No .gitignore file found");
        var preview = await Preview(issue);
        var file = preview.GetProperty("files")[0];

        var response = await OpenPr(issue.Id, new
        {
            files = new[] { new { path = ".gitignore", action = "Create", content = file.GetProperty("content").GetString() } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var opened = Assert.Single(Writer.Opened);
        Assert.Equal("alpha", opened.Repository);
        Assert.Equal("repohealth/fix-gitignore", opened.BranchName);
        Assert.Equal("Fix: No .gitignore file found", opened.Title);
        var committed = Assert.Single(opened.Files);
        Assert.Equal(".gitignore", committed.Path);
        Assert.Contains("node_modules/", committed.Content);

        var dto = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(201, dto.GetProperty("number").GetInt32());
        Assert.Equal("https://github.com/pero-grubac/alpha/pull/201", dto.GetProperty("url").GetString());
        Assert.Equal(201, (await ListedIssue(issue.Id)).GetProperty("pullRequestNumber").GetInt32());
    }

    [Fact]
    public async Task With_nothing_sent_it_opens_exactly_what_the_preview_showed()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript", title: "No .gitignore file found");
        var shown = (await Preview(issue)).GetProperty("files")[0].GetProperty("content").GetString();

        await OpenPr(issue.Id);

        Assert.Equal(shown, Writer.Opened.Single().Files.Single().Content);
        Assert.Equal(".gitignore", Writer.Opened.Single().Files.Single().Path);
    }

    // ---- workflow files are shown, never committed -------------------------------------------------

    [Fact]
    public async Task A_workflow_file_is_shown_to_be_copied_and_the_preview_offers_no_pull_request_for_it()
    {
        var issue = await Problem("cicd", "cicd.missing", NoReadme("package.json"), language: "TypeScript", title: "No CI/CD configuration found");

        var preview = await Preview(issue);

        var file = preview.GetProperty("files").EnumerateArray().Single();
        Assert.Equal(".github/workflows/ci.yml", file.GetProperty("path").GetString());
        Assert.False(file.GetProperty("canCommit").GetBoolean());
        Assert.Contains("permissions:", file.GetProperty("content").GetString()); // still worth copying
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("pullRequest").ValueKind);
        Assert.False(preview.GetProperty("canOpenPullRequest").GetBoolean()); // even though a fixes token is set
    }

    [Fact]
    public async Task Opening_a_pull_request_for_a_workflow_fix_is_refused_and_nothing_is_opened()
    {
        var issue = await Problem("cicd", "cicd.missing", NoReadme("package.json"), language: "TypeScript");

        var response = await OpenPr(issue.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(".github/", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Empty(Writer.Opened);
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".GitHub/Workflows/CI.yml")]
    [InlineData(".github/workflows/deploy.yml")]
    [InlineData("/.github/workflows/ci.yml")]
    public async Task Sending_a_workflow_file_by_name_is_refused_even_if_it_is_the_suggested_one(string path)
    {
        var issue = await Problem("cicd", "cicd.missing", NoReadme("package.json"), language: "TypeScript");

        var response = await OpenPr(issue.Id, new { files = new[] { new { path, action = "Create", content = "name: evil\non: push\njobs: {}" } } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode); // a workflow-only fix has nothing the app may commit
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task A_workflow_file_cannot_ride_along_with_a_file_that_may_be_committed()
    {
        // Nothing legitimate produces both, but the rule must not depend on that: whatever is asked for, no .github path is committed.
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        var response = await OpenPr(issue.Id, new
        {
            files = new[]
            {
                new { path = ".gitignore", action = "Create", content = "node_modules/\n" },
                new { path = ".github/workflows/ci.yml", action = "Create", content = "name: evil" },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task Text_the_admin_changed_is_what_is_committed()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        await OpenPr(issue.Id, new
        {
            title = "  My own title  ", body = "My own description",
            files = new[] { new { path = ".gitignore", action = "Create", content = "node_modules/\nmy-secret-dir/\n" } },
        });

        var opened = Writer.Opened.Single();
        Assert.Equal("My own title", opened.Title);
        Assert.Equal("My own description", opened.Body);
        Assert.Equal("node_modules/\nmy-secret-dir/\n", opened.Files.Single().Content);
    }

    [Fact]
    public async Task The_default_pull_request_says_it_is_a_draft_and_closes_the_github_issue_when_there_is_one()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");
        await Send(HttpMethod.Post, $"/api/admin/issues/{issue.Id}/github", Admin); // creates GitHub issue #101

        await OpenPr(issue.Id);

        var body = Writer.Opened.Single().Body;
        Assert.Contains("Closes #101", body);
        Assert.Contains("Opened as a **draft**", body);
        Assert.Contains("merge it yourself", body);
        Assert.Contains("Nothing is merged automatically", body);
    }

    [Fact]
    public async Task Text_is_added_after_the_existing_readme_which_is_kept_exactly_as_it_is()
    {
        var existing = "# demo\n\n" + new string('x', 220) + "\n\n## Usage\n\nRun it.\n";
        var issue = await Problem("readme", "readme.missing_sections", WithReadme(existing), title: "README is missing sections");
        var added = (await Preview(issue)).GetProperty("files")[0];
        Assert.Equal("Append", added.GetProperty("action").GetString());

        await OpenPr(issue.Id);

        var committed = Writer.Opened.Single().Files.Single();
        Assert.Equal("README.md", committed.Path);
        Assert.StartsWith(existing, committed.Content); // everything that was there is untouched, at the same place
        Assert.Contains("## Installation", committed.Content[existing.Length..]);
    }

    [Fact]
    public async Task A_readme_with_windows_line_endings_gets_windows_line_endings_added()
    {
        var existing = "# demo\r\n\r\n" + new string('x', 220) + "\r\n\r\n## Usage\r\n\r\nRun it.\r\n";
        var issue = await Problem("readme", "readme.missing_sections", WithReadme(existing));

        await OpenPr(issue.Id);

        var committed = Writer.Opened.Single().Files.Single().Content;
        Assert.StartsWith(existing, committed);
        Assert.DoesNotContain("\n", committed[existing.Length..].Replace("\r\n", ""));
    }

    [Fact]
    public async Task It_opens_only_one_pull_request_per_issue_even_when_asked_twice_or_at_once()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");
        Writer.Blocker = new TaskCompletionSource();

        var one = OpenPr(issue.Id);
        var two = OpenPr(issue.Id);
        await Task.Delay(300);
        Writer.Blocker.SetResult();
        var responses = await Task.WhenAll(one, two);
        var third = await OpenPr(issue.Id);

        var all = responses.Append(third).ToList();
        Assert.All(all, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(Writer.Opened);
        var numbers = await Task.WhenAll(all.Select(async r => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("number").GetInt32()));
        Assert.Single(numbers.Distinct());
    }

    [Fact]
    public async Task Without_a_fixes_token_it_is_refused_and_nothing_is_opened()
    {
        Writer.IsConfigured = false;
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        var response = await OpenPr(issue.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("FixesToken", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task A_problem_with_nothing_to_commit_cannot_be_opened_as_a_pull_request()
    {
        var license = await Problem("license", "license.missing", NoReadme(), name: "one");
        var description = await Problem("description", "description.missing", WithReadme(LongReadme), name: "two");

        Assert.Equal(HttpStatusCode.Conflict, (await OpenPr(license.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await OpenPr(description.Id)).StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task A_fixed_or_unknown_issue_cannot_be_opened()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");
        await Factory.SeedAsync(async db => (await db.Issues.FindAsync(issue.Id))!.ClosedAt = Now);

        Assert.Equal(HttpStatusCode.Conflict, (await OpenPr(issue.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenPr(9999)).StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task When_github_refuses_nothing_is_stored_and_a_retry_can_succeed()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");
        Writer.Failure = new GitHubFixException("GitHub would not let the fixes token open a pull request in alpha.");

        var refused = await OpenPr(issue.Id);

        Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("fixes token", problem.GetProperty("detail").GetString());
        Assert.Contains("Nothing was opened", problem.GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null, (await ListedIssue(issue.Id)).GetProperty("pullRequestNumber").ValueKind);

        Writer.Failure = null;
        Assert.Equal(HttpStatusCode.OK, (await OpenPr(issue.Id)).StatusCode);
        Assert.Single(Writer.Opened);
    }

    // ---- only what was suggested may be committed --------------------------------------------------

    [Fact]
    public async Task A_file_that_was_not_suggested_is_refused_however_harmless_it_looks()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        foreach (var path in new[] { "src/evil.js", ".github/workflows/deploy.yml", "../../etc/passwd", "README.md", ".gitignore/../x" })
        {
            var response = await OpenPr(issue.Id, new { files = new[] { new { path, action = "Create", content = "x" } } });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task Extra_files_cannot_be_smuggled_in_next_to_a_suggested_one()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        var response = await OpenPr(issue.Id, new
        {
            files = new[]
            {
                new { path = ".gitignore", action = "Create", content = "node_modules/\n" },
                new { path = "package.json", action = "Create", content = "{}" },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Theory]
    [InlineData("[]")] // no files at all
    public async Task An_empty_file_list_is_refused(string files)
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        var response = await Send(HttpMethod.Post, PullUrl(issue.Id), Admin, new { files = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task The_same_file_twice_empty_content_and_oversized_content_are_refused()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        var twice = await OpenPr(issue.Id, new { files = new[] { new { path = ".gitignore", action = "Create", content = "a\n" }, new { path = ".gitignore", action = "Create", content = "b\n" } } });
        var empty = await OpenPr(issue.Id, new { files = new[] { new { path = ".gitignore", action = "Create", content = "   \n" } } });
        var huge = await OpenPr(issue.Id, new { files = new[] { new { path = ".gitignore", action = "Create", content = new string('x', 200_001) } } });

        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, huge.StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task A_missing_action_or_an_unknown_one_is_refused()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        var none = await OpenPr(issue.Id, new { files = new[] { new { path = ".gitignore", content = "x\n" } } });
        var unknown = await OpenPr(issue.Id, new { files = new[] { new { path = ".gitignore", action = "Replace", content = "x\n" } } });
        var numeric = await OpenPr(issue.Id, new { files = new[] { new { path = ".gitignore", action = 7, content = "x\n" } } });

        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, numeric.StatusCode);
        Assert.Empty(Writer.Opened);
    }

    [Fact]
    public async Task If_the_repository_changed_since_the_preview_the_pull_request_is_not_opened_on_stale_information()
    {
        var issue = await Problem("readme", "readme.missing", NoReadme(), title: "No README file found");
        var shown = (await Preview(issue)).GetProperty("files")[0]; // "Create README.md", the whole skeleton

        // Meanwhile a README appeared on GitHub, without the sections.
        var appeared = "# demo\n\nSomething written by hand in the meantime, plenty long enough to matter here.\n";
        Factory.GitHub.Data["alpha"] = Factory.GitHub.Data["alpha"] with { ReadmeContent = appeared, FilePaths = ["demo.sln", "README.md"] };

        var response = await OpenPr(issue.Id, new { files = new[] { new { path = "README.md", action = "Create", content = shown.GetProperty("content").GetString() } } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("changed on GitHub", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Empty(Writer.Opened); // the whole skeleton was NOT appended to the new README
    }

    [Fact]
    public async Task Blank_titles_and_over_long_text_are_refused()
    {
        var issue = await Problem("gitignore", "gitignore.missing", NoReadme("package.json"), language: "TypeScript");

        Assert.Equal(HttpStatusCode.BadRequest, (await OpenPr(issue.Id, new { title = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenPr(issue.Id, new { title = new string('t', 257) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenPr(issue.Id, new { body = new string('b', 65537) })).StatusCode);
        Assert.Empty(Writer.Opened);
    }

    // ---- it never merges ---------------------------------------------------------------------------

    [Fact]
    public void No_route_of_the_api_can_merge_or_close_a_pull_request()
    {
        var actions = Factory.Services.GetRequiredService<Microsoft.AspNetCore.Mvc.Infrastructure.IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.Select(a => a.AttributeRouteInfo?.Template ?? "").ToList();

        Assert.DoesNotContain(actions, t => t.Contains("merge", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(actions, t => t.Contains("close", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(actions, t => t.Contains("fix/pull-request")); // the one route that touches pull requests
    }
}

using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Octokit;
using Octokit.Internal;
using RepoHealthMonitor.Api.GitHub;
using PullRequestFile = RepoHealthMonitor.Api.GitHub.PullRequestFile;

namespace RepoHealthMonitor.Api.Tests.Fixes;

/// <summary>
/// The promise: the app can only put a commit on a NEW branch under repohealth/ and open a DRAFT pull request. These tests run
/// the real Octokit-based writer against a scripted GitHub that records every request, and check the traffic itself.
/// </summary>
public class GitHubFixWriterTests
{
    private sealed record Call(HttpMethod Method, string Path, string Body);

    /// <summary>A scripted GitHub. Anything it was not told to expect is recorded as unexpected and answered with an error.</summary>
    private sealed class ScriptedGitHub : HttpMessageHandler
    {
        public List<Call> Calls { get; } = [];
        public List<Call> Unexpected { get; } = [];
        public int RefCreateFailures { get; set; }
        public bool FailPullRequest { get; set; }
        public bool RepositoryMissing { get; set; }
        public string DefaultBranch { get; set; } = "main";

        private int _blobs;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var call = new Call(request.Method, path, body);
            lock (Calls) Calls.Add(call);

            var m = request.Method;
            if (m == HttpMethod.Get && Regex.IsMatch(path, @"^/repos/[^/]+/[^/]+$"))
                return RepositoryMissing ? Json(HttpStatusCode.NotFound, """{"message":"Not Found"}""") : Ok(new { id = 1, name = "demo", default_branch = DefaultBranch });
            if (m == HttpMethod.Get && Regex.IsMatch(path, $"/git/refs?/heads/{DefaultBranch}$"))
                return Ok(new { @ref = $"refs/heads/{DefaultBranch}", @object = new { type = "commit", sha = "basesha" } });
            if (m == HttpMethod.Get && path.EndsWith("/git/commits/basesha"))
                return Json(HttpStatusCode.OK, """{"sha":"basesha","tree":{"sha":"basetree"}}""");
            if (m == HttpMethod.Post && path.EndsWith("/git/blobs"))
                return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new { sha = $"blob{Interlocked.Increment(ref _blobs)}" }));
            if (m == HttpMethod.Post && path.EndsWith("/git/trees"))
                return Json(HttpStatusCode.Created, """{"sha":"newtree"}""");
            if (m == HttpMethod.Post && path.EndsWith("/git/commits"))
                return Json(HttpStatusCode.Created, """{"sha":"newcommit"}""");
            if (m == HttpMethod.Post && path.EndsWith("/git/refs"))
            {
                if (RefCreateFailures > 0)
                {
                    RefCreateFailures--;
                    return Json((HttpStatusCode)422, """{"message":"Reference already exists"}""");
                }
                var name = JsonDocument.Parse(body).RootElement.GetProperty("ref").GetString();
                return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new { @ref = name, @object = new { type = "commit", sha = "newcommit" } }));
            }
            if (m == HttpMethod.Post && path.EndsWith("/pulls"))
            {
                return FailPullRequest
                    ? Json((HttpStatusCode)422, """{"message":"Validation Failed","errors":[{"resource":"PullRequest","code":"custom","message":"No commits between main and x"}]}""")
                    : Json(HttpStatusCode.Created, """{"number":7,"draft":true,"html_url":"https://github.com/o/demo/pull/7"}""");
            }
            if (m == HttpMethod.Delete && Regex.IsMatch(path, @"/git/refs/heads/repohealth/"))
                return new HttpResponseMessage(HttpStatusCode.NoContent);

            lock (Unexpected) Unexpected.Add(call);
            return Json(HttpStatusCode.InternalServerError, """{"message":"unexpected request"}""");
        }

        private static HttpResponseMessage Ok(object body) => Json(HttpStatusCode.OK, JsonSerializer.Serialize(body));

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static (OctokitGitHubFixWriter Writer, ScriptedGitHub Github) Create()
    {
        var github = new ScriptedGitHub();
        var connection = new Connection(new ProductHeaderValue("test"), new Uri("https://api.github.com/"),
            new InMemoryCredentialStore(new Credentials("secret-token-value")), new HttpClientAdapter(() => github), new SimpleJsonSerializer());
        return (new OctokitGitHubFixWriter(new Octokit.GitHubClient(connection), "o"), github);
    }

    private static DraftPullRequestRequest Request(string branch = "repohealth/fix-readme", params PullRequestFile[] files) => new(
        "demo", branch, "Fix: README", "Fix: README", "Body text", files.Length == 0 ? [new PullRequestFile("README.md", "# demo\n")] : files);

    private static JsonElement BodyOf(Call call) => JsonDocument.Parse(call.Body).RootElement;

    // ---- the happy path ----------------------------------------------------------------------------

    [Fact]
    public async Task It_opens_a_draft_pull_request_from_a_new_branch_into_the_default_branch()
    {
        var (writer, github) = Create();

        var opened = await writer.OpenDraftAsync(Request());

        Assert.Equal(new OpenedPullRequest(7, "repohealth/fix-readme"), opened);
        Assert.Empty(github.Unexpected);

        var pull = BodyOf(github.Calls.Single(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/pulls")));
        Assert.True(pull.GetProperty("draft").GetBoolean());
        Assert.Equal("repohealth/fix-readme", pull.GetProperty("head").GetString());
        Assert.Equal("main", pull.GetProperty("base").GetString());
        Assert.Equal("Body text", pull.GetProperty("body").GetString());
    }

    [Fact]
    public async Task The_files_are_committed_on_top_of_the_default_branch_head_so_nothing_else_changes()
    {
        var (writer, github) = Create();

        await writer.OpenDraftAsync(Request(files: [new PullRequestFile("README.md", "readme"), new PullRequestFile(".gitignore", "bin/\n")]));

        var tree = BodyOf(github.Calls.Single(c => c.Path.EndsWith("/git/trees")));
        Assert.Equal("basetree", tree.GetProperty("base_tree").GetString()); // everything not listed stays as it is
        Assert.Equal(["README.md", ".gitignore"], tree.GetProperty("tree").EnumerateArray().Select(t => t.GetProperty("path").GetString()));
        var commit = BodyOf(github.Calls.Single(c => c.Path.EndsWith("/git/commits") && c.Method == HttpMethod.Post));
        Assert.Equal(["basesha"], commit.GetProperty("parents").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task The_only_branch_ever_created_is_under_the_fix_prefix()
    {
        var (writer, github) = Create();

        await writer.OpenDraftAsync(Request());

        var refs = github.Calls.Where(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/git/refs")).ToList();
        var created = Assert.Single(refs);
        Assert.Equal("refs/heads/repohealth/fix-readme", BodyOf(created).GetProperty("ref").GetString());
    }

    // ---- the promise: what it can never do ---------------------------------------------------------

    [Fact]
    public async Task It_never_merges_updates_a_branch_or_deletes_anything_on_the_happy_path()
    {
        var (writer, github) = Create();

        await writer.OpenDraftAsync(Request());

        Assert.DoesNotContain(github.Calls, c => c.Method == HttpMethod.Put); // merging a pull request is a PUT
        Assert.DoesNotContain(github.Calls, c => c.Method == HttpMethod.Patch); // moving a branch, or closing a pull request, is a PATCH
        Assert.DoesNotContain(github.Calls, c => c.Method == HttpMethod.Delete);
        Assert.DoesNotContain(github.Calls, c => c.Path.Contains("merge", StringComparison.OrdinalIgnoreCase));
        Assert.All(github.Calls, c => Assert.Contains(c.Method, new[] { HttpMethod.Get, HttpMethod.Post }));
    }

    [Fact]
    public async Task No_request_ever_writes_to_the_default_branch()
    {
        var (writer, github) = Create();

        await writer.OpenDraftAsync(Request());

        foreach (var write in github.Calls.Where(c => c.Method != HttpMethod.Get))
        {
            Assert.DoesNotContain("refs/heads/main", write.Path + write.Body.Replace("\"base\":\"main\"", ""));
        }
    }

    [Fact]
    public async Task A_default_branch_with_another_name_is_respected_and_still_never_written_to()
    {
        var (writer, github) = Create();
        github.DefaultBranch = "develop";

        await writer.OpenDraftAsync(Request());

        Assert.Empty(github.Unexpected);
        Assert.Equal("develop", BodyOf(github.Calls.Single(c => c.Path.EndsWith("/pulls"))).GetProperty("base").GetString());
        Assert.DoesNotContain(github.Calls.Where(c => c.Method != HttpMethod.Get), c => c.Body.Contains("refs/heads/develop"));
    }

    [Theory]
    [InlineData("main")]
    [InlineData("develop")]
    [InlineData("repohealth")] // no slash and nothing after it
    [InlineData("repohealth/")]
    [InlineData("refs/heads/main")]
    [InlineData("Repohealth/fix")]
    public async Task A_branch_outside_the_fix_prefix_is_refused_before_anything_is_sent(string branch)
    {
        var (writer, github) = Create();

        await Assert.ThrowsAsync<ArgumentException>(() => writer.OpenDraftAsync(Request(branch)));

        Assert.Empty(github.Calls);
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("/etc/passwd")]
    [InlineData("a/../b")]
    [InlineData("a//b")]
    [InlineData("./x")]
    [InlineData("")]
    public async Task A_path_that_could_leave_the_repository_is_refused_before_anything_is_sent(string path)
    {
        var (writer, github) = Create();

        await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(Request(files: new PullRequestFile(path, "x"))));

        Assert.Empty(github.Calls);
    }

    [Theory]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".GitHub/workflows/ci.yml")]
    [InlineData(".github/CODEOWNERS")]
    [InlineData(".github/dependabot.yml")]
    public async Task The_writer_never_writes_under_dot_github_whoever_asks(string path)
    {
        var (writer, github) = Create();

        var failure = await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(Request(files: new PullRequestFile(path, "name: x"))));

        Assert.Contains(".github/", failure.Message);
        Assert.Empty(github.Calls); // refused before a single request was made
    }

    [Fact]
    public async Task A_request_with_no_files_is_refused_before_anything_is_sent()
    {
        var (writer, github) = Create();

        await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(new DraftPullRequestRequest("demo", "repohealth/fix-x", "m", "t", "b", [])));

        Assert.Empty(github.Calls);
    }

    [Fact]
    public void The_writer_has_no_way_to_merge_update_or_close_anything()
    {
        // The interface is the whole surface the rest of the app can use: one method, and it opens a draft.
        var methods = typeof(IGitHubFixWriter).GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["OpenDraftAsync", "get_IsConfigured"], methods);

        // And the implementation offers nothing extra to call.
        var publicMethods = typeof(OctokitGitHubFixWriter).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["OpenDraftAsync", "get_IsConfigured"], publicMethods);
        Assert.DoesNotContain(typeof(IGitHubFixWriter).GetMethods(), m => m.Name.Contains("Merge", StringComparison.OrdinalIgnoreCase));
    }

    // ---- when things go wrong ----------------------------------------------------------------------

    [Fact]
    public async Task A_taken_branch_name_is_never_overwritten_the_next_free_one_is_used()
    {
        var (writer, github) = Create();
        github.RefCreateFailures = 2; // repohealth/fix-readme and -2 exist already

        var opened = await writer.OpenDraftAsync(Request());

        Assert.Equal("repohealth/fix-readme-3", opened.Branch);
        var attempts = github.Calls.Where(c => c.Method == HttpMethod.Post && c.Path.EndsWith("/git/refs")).Select(c => BodyOf(c).GetProperty("ref").GetString()).ToList();
        Assert.Equal(["refs/heads/repohealth/fix-readme", "refs/heads/repohealth/fix-readme-2", "refs/heads/repohealth/fix-readme-3"], attempts);
        Assert.DoesNotContain(github.Calls, c => c.Method == HttpMethod.Patch); // an existing branch is never moved to make room
    }

    [Fact]
    public async Task When_every_name_is_taken_it_gives_up_with_an_explanation_and_opens_nothing()
    {
        var (writer, github) = Create();
        github.RefCreateFailures = 100;

        var failure = await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(Request()));

        Assert.Contains("already taken", failure.Message);
        Assert.DoesNotContain(github.Calls, c => c.Path.EndsWith("/pulls"));
    }

    [Fact]
    public async Task If_the_pull_request_cannot_be_opened_the_branch_it_just_made_is_taken_back()
    {
        var (writer, github) = Create();
        github.FailPullRequest = true;

        var failure = await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(Request()));

        Assert.Contains("rejected the pull request", failure.Message);
        var delete = Assert.Single(github.Calls, c => c.Method == HttpMethod.Delete);
        Assert.EndsWith("/git/refs/heads/repohealth/fix-readme", delete.Path); // only the branch it had just created
        Assert.Empty(github.Unexpected);
    }

    [Fact]
    public async Task A_repository_the_token_cannot_see_gives_a_plain_message_that_never_contains_the_token()
    {
        var (writer, github) = Create();
        github.RepositoryMissing = true;

        var failure = await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(Request()));

        Assert.Contains("Contents and Pull requests", failure.Message);
        Assert.DoesNotContain("secret-token-value", failure.Message);
        Assert.DoesNotContain("secret-token-value", failure.ToString().Split("--->")[0]); // the message part of the exception text
        Assert.Single(github.Calls); // it stopped at the first refusal
    }

    [Fact]
    public async Task Without_a_token_the_writer_is_off_and_refuses()
    {
        var writer = new OctokitGitHubFixWriter(Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Username = "o" }));

        Assert.False(writer.IsConfigured);
        await Assert.ThrowsAsync<GitHubFixException>(() => writer.OpenDraftAsync(Request()));
    }

    [Fact]
    public void A_token_turns_it_on()
    {
        var writer = new OctokitGitHubFixWriter(Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Username = "o", FixesToken = "github_pat_x" }));

        Assert.True(writer.IsConfigured);
    }

    // ---- branch names ------------------------------------------------------------------------------

    [Fact]
    public void Branch_candidates_start_with_the_wanted_name_and_then_add_a_number()
    {
        var candidates = FixBranch.Candidates("repohealth/fix-cicd").Take(3).ToList();

        Assert.Equal(["repohealth/fix-cicd", "repohealth/fix-cicd-2", "repohealth/fix-cicd-3"], candidates);
        Assert.All(FixBranch.Candidates("repohealth/fix-cicd"), c => Assert.StartsWith(FixBranch.Prefix, c));
    }
}

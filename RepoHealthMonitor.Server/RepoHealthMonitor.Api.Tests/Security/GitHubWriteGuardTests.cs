using System.Text.RegularExpressions;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// "Nothing in this app can change your repositories except by opening a draft pull request from a new branch, or creating an
/// issue." These tests read the application's own source and fail if any other write to GitHub ever appears, or if one moves
/// out of the two small classes that are allowed to make them. They are the tripwire behind the runtime tests of the writers.
/// </summary>
public partial class GitHubWriteGuardTests
{
    private static readonly string ApiRoot = FindApiRoot();

    private static string FindApiRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RepoHealthMonitor.slnx")))
            dir = dir.Parent;

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("The solution folder was not found."), "RepoHealthMonitor.Api");
    }

    /// <summary>Every C# file of the API (generated code and build output excluded), with its text, code comments removed.</summary>
    private static IReadOnlyDictionary<string, string> Sources() =>
        Directory.EnumerateFiles(ApiRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"))
            .ToDictionary(f => Path.GetFileName(f), f => StripComments(File.ReadAllText(f)));

    /// <summary>
    /// Removes comments, but keeps every string whole. A "//" inside "https://..." is text, not a comment, and treating it as one
    /// would hide the code after it from these checks.
    /// </summary>
    private static string StripComments(string code)
    {
        var output = new System.Text.StringBuilder(code.Length);
        var i = 0;
        while (i < code.Length)
        {
            var c = code[i];
            var next = i + 1 < code.Length ? code[i + 1] : '\0';

            if (c == '/' && next == '/')
            {
                while (i < code.Length && code[i] != '\n') i++; // the line break stays
            }
            else if (c == '/' && next == '*')
            {
                var end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? code.Length : end + 2;
            }
            else if (c == '"' && code.AsSpan(i).StartsWith("\"\"\""))
            {
                // A raw string literal: as many closing quotes as opened it.
                var quotes = 0;
                while (i + quotes < code.Length && code[i + quotes] == '"') quotes++;
                var close = code.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
                var stop = close < 0 ? code.Length : close + quotes;
                output.Append(code, i, stop - i);
                i = stop;
            }
            else if (c == '"' || c == '\'')
            {
                var verbatim = c == '"' && i > 0 && (code[i - 1] == '@' || (i > 1 && code[i - 1] == '$' && code[i - 2] == '@') || (code[i - 1] == '$' && i > 1 && code[i - 2] == '@'));
                var start = i++;
                while (i < code.Length)
                {
                    if (code[i] == '\\' && !verbatim) { i += 2; continue; }
                    if (code[i] == c)
                    {
                        if (verbatim && i + 1 < code.Length && code[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                output.Append(code, start, Math.Min(i, code.Length) - start);
            }
            else
            {
                output.Append(c);
                i++;
            }
        }
        return output.ToString();
    }

    private static IEnumerable<string> FilesMatching(string pattern) =>
        Sources().Where(s => Regex.IsMatch(s.Value, pattern)).Select(s => s.Key).Order();

    private const string ClientFile = "OctokitGitHubClient.cs";
    private const string IssueWriterFile = "OctokitGitHubIssueWriter.cs";
    private const string FixWriterFile = "OctokitGitHubFixWriter.cs";

    // ---- who may talk to GitHub at all -------------------------------------------------------------

    [Fact]
    public void The_source_was_found()
    {
        Assert.True(Sources().Count > 40, $"only {Sources().Count} source files found under {ApiRoot}");
        Assert.True(Sources().ContainsKey(FixWriterFile));
    }

    [Fact]
    public void Only_the_three_github_classes_use_the_github_library_at_all()
    {
        var users = FilesMatching(@"using\s+Octokit\b|\bOctokit\.[A-Z]");

        Assert.Equal(new[] { FixWriterFile, IssueWriterFile, ClientFile }.Order(), users);
    }

    [Fact]
    public void The_only_other_code_that_makes_web_requests_is_the_sign_in_client_and_it_only_talks_to_github_com()
    {
        Assert.Equal(["GitHubOAuthClient.cs"], FilesMatching(@"\bHttpClient\b|HttpRequestMessage|\.GetAsync\(|\.PostAsync\(|\.SendAsync\("));

        var oauth = Sources()["GitHubOAuthClient.cs"];
        // Every address it can call is a fixed one; no part of a URL comes from a request.
        var urls = Regex.Matches(oauth, "\"(https?://[^\"]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(urls);
        Assert.All(urls, u => Assert.Matches(@"^https://(github\.com|api\.github\.com)/", u));
    }

    // ---- things this app must never be able to do --------------------------------------------------

    [Theory]
    [InlineData(@"\.Merge\w*\s*\(", "merge anything")]
    [InlineData(@"MergePullRequest|PullRequest\.Merge|IsMerged\s*=\s*true", "merge a pull request")]
    [InlineData(@"Reference\.Update\b|Git\.Reference\.Update", "move a branch or tag")]
    [InlineData(@"\.Repository\.Delete\b|Repository\.Edit\b|Repository\.Transfer|Repository\.Create\b", "delete, edit, transfer or create repositories")]
    [InlineData(@"Repository\.Branch\b|BranchProtection|\.Protection\b", "change branch protection")]
    [InlineData(@"Content\.(CreateFile|UpdateFile|DeleteFile)|\.Content\.(Create|Update|Delete)", "write files through the contents API")]
    [InlineData(@"Repository\.(Collaborator|Hooks|DeployKeys|Forks|Invitation|Page|Comment|Statuses|Release)\b", "change collaborators, hooks, keys, forks, pages or releases")]
    [InlineData(@"Issue\.(Update|Comment|Labels|Assignee|Milestone|Timeline)\b|Issue\.Lock|Issue\.Unlock", "edit or comment on existing issues")]
    [InlineData(@"PullRequest\.(Update|Review|Comment|Files|Merge|Close|RequestReview)|PullRequestReview", "touch existing pull requests")]
    [InlineData(@"\bActions\b\.|Workflows?\.Run|Workflows?\.Dispatch|Organization\.|Enterprise\.|Gist\.|Miscellaneous\.|User\.(Email|GitSsh|GpgKey|Administration)", "run workflows, or touch organisations, gists or account settings")]
    public void Nowhere_in_the_application_can_it(string forbiddenPattern, string what)
    {
        var offenders = FilesMatching(forbiddenPattern);

        Assert.True(!offenders.Any(), $"code that could {what} appears in: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void Nothing_uses_a_delete_or_patch_or_put_verb_towards_github_except_the_one_branch_clean_up()
    {
        // The library's write helpers by name, anywhere in the three GitHub classes.
        foreach (var file in new[] { ClientFile, IssueWriterFile })
        {
            var code = Sources()[file];
            Assert.DoesNotMatch(@"\.(Delete|Update|Edit|Merge|Patch|Put)\s*\(", code);
        }

        var fix = Sources()[FixWriterFile];
        var deletes = Regex.Matches(fix, @"\.(Delete|Update|Edit|Merge|Patch|Put)\w*\s*\(").Select(m => m.Value.Trim()).ToList();
        Assert.Equal([".Delete("], deletes); // exactly one, and it is the reference clean-up checked below
    }

    // ---- what each of the two writers may do -------------------------------------------------------

    [Fact]
    public void The_scanner_side_of_github_only_reads()
    {
        var code = Sources()[ClientFile];

        Assert.DoesNotMatch(@"\.(Create|Update|Delete|Edit|Merge|Patch|Put|Post|Add|Remove|Fork|Star|Lock)\w*\s*\(", code);
        // The reads it does use, listed so a new one has to be noticed.
        var calls = Regex.Matches(code, @"_client\.[A-Za-z.]+").Select(m => m.Value).Distinct().Order().ToList();
        Assert.All(calls, c => Assert.Matches(@"^_client\.(Repository\.(GetAllForUser|GetAllForCurrent|Content\.(GetReadme|GetRawContent)|Commit\.GetAll)|Git\.Tree\.GetRecursive|Credentials)$", c));
    }

    [Fact]
    public void Creating_an_issue_is_the_only_write_the_issue_writer_has()
    {
        var code = Sources()[IssueWriterFile];

        var calls = Regex.Matches(code, @"_client\.[A-Za-z.]+").Select(m => m.Value).Distinct().ToList();
        Assert.Equal(["_client.Issue.Create"], calls);
    }

    [Fact]
    public void The_fix_writer_only_makes_the_calls_needed_to_put_one_commit_on_a_new_branch_and_open_a_draft()
    {
        var code = Sources()[FixWriterFile];

        var calls = Regex.Matches(code, @"_client!?\.[A-Za-z.]+").Select(m => m.Value.Replace("!", "")).Distinct().Order().ToList();
        Assert.Equal(
            [
                "_client.Git.Blob.Create", "_client.Git.Commit.Create", "_client.Git.Commit.Get", "_client.Git.Reference.Create",
                "_client.Git.Reference.Delete", "_client.Git.Reference.Get", "_client.Git.Tree.Create",
                "_client.PullRequest.Create", "_client.Repository.Get",
            ],
            calls);
    }

    [Fact]
    public void The_pull_request_is_always_a_draft_and_the_branch_is_always_created_never_updated()
    {
        var code = Sources()[FixWriterFile];

        Assert.Contains("Draft = true", code);
        Assert.DoesNotMatch(@"Draft\s*=(?!\s*true\b)", code); // never something a caller could switch off
        Assert.Single(Regex.Matches(code, @"new\s+NewReference\("));
        Assert.Contains("$\"refs/heads/{candidate}\"", code); // the only reference it ever creates is a candidate name (which is prefix-checked)
        Assert.Contains("FixBranch.Candidates(request.BranchName)", code);
    }

    [Fact]
    public void The_only_branch_it_deletes_is_one_it_made_a_moment_ago_and_only_under_the_fix_prefix()
    {
        var code = Sources()[FixWriterFile];

        var deleteMethod = code[code.IndexOf("TryDeleteBranchAsync(string", StringComparison.Ordinal)..];
        Assert.Contains("StartsWith(FixBranch.Prefix", deleteMethod[..deleteMethod.IndexOf("Reference.Delete", StringComparison.Ordinal)]);
        // It is only ever called from the failure path of the pull request that follows creating that very branch.
        Assert.Single(Regex.Matches(code, @"await TryDeleteBranchAsync\("));
    }

    [Fact]
    public void Workflow_files_are_refused_in_the_writer_and_again_in_the_service_that_calls_it()
    {
        // Two independent places, so removing one guard is not enough to let a workflow file through.
        Assert.Contains("FixFile.IsProtectedPath(file.Path)", Sources()[FixWriterFile]);
        Assert.Contains("CanCommit", Sources()["FixPullRequestService.cs"]);
        Assert.Contains("IsProtectedPath", Sources()["FixModels.cs"]);
    }

    [Fact]
    public void The_branch_prefix_guard_runs_before_anything_is_sent()
    {
        var code = Sources()[FixWriterFile];

        var guard = code.IndexOf("FixBranch.Candidates(request.BranchName)", StringComparison.Ordinal);
        var firstCall = code.IndexOf("_client.Repository.Get", StringComparison.Ordinal);
        Assert.True(guard > 0 && guard < firstCall, "the branch name must be validated before the first request to GitHub");
    }

    // ---- who may trigger the writers ----------------------------------------------------------------

    [Fact]
    public void Only_the_two_services_behind_the_admin_routes_can_reach_the_writers()
    {
        var users = FilesMatching(@"\bIGitHubFixWriter\b|\bIGitHubIssueWriter\b");

        // The interfaces and their implementations, the two services that use them, the controller that puts those behind the
        // admin policy (it only reads the "is it set up" flag), and the place the app is put together.
        Assert.Subset(
            new HashSet<string>(["IGitHubFixWriter.cs", "IGitHubIssueWriter.cs", "OctokitGitHubFixWriter.cs", "OctokitGitHubIssueWriter.cs",
                "FixPullRequestService.cs", "GitHubIssueService.cs", "IssuesController.cs", "Program.cs"]),
            users.ToHashSet());
    }

    [Fact]
    public void Only_the_issues_controller_can_call_the_services_that_write()
    {
        // A class asking for either service in its constructor or fields (using their constants in a DTO is not that).
        var callers = FilesMatching(@"\b(FixPullRequestService|GitHubIssueService)\s+\w+\s*[,)=;]");

        Assert.Equal(new[] { "IssuesController.cs" }, callers.Where(f => f != "Program.cs"));
    }

    [Fact]
    public void The_scanner_and_the_sync_never_touch_a_writer()
    {
        var scanSide = new[] { "ScannerService.cs", "RepositorySyncService.cs", "ScanScheduler.cs", "ScanCoordinator.cs", "ReportService.cs" };
        foreach (var file in scanSide)
            Assert.DoesNotMatch(@"IGitHubFixWriter|IGitHubIssueWriter", Sources()[file]);
    }

    [Fact]
    public void Nothing_is_ever_written_to_github_from_a_get_endpoint_or_the_background_scan()
    {
        // The writers are only injected into services that admin POST routes call; the controllers that own GET routes
        // for guests and friends never see them.
        foreach (var file in new[] { "PublicReposController.cs", "FriendReposController.cs", "FriendSessionController.cs", "AuthController.cs", "GitHubLoginController.cs" })
            Assert.DoesNotMatch(@"Writer|PullRequest|GitHubIssueService|FixService", Sources()[file]);
    }
}

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Fixes;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/issues")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class IssuesController(
    AppDbContext db,
    IEnumerable<IChecker> checkers,
    IGitHubIssueWriter githubIssues,
    GitHubIssueService gitHubIssueService,
    IGitHubFixWriter fixWriter,
    FixService fixService,
    FixPullRequestService fixPullRequests,
    TimeProvider clock) : ControllerBase
{
    /// <summary>
    /// Issues across all repositories. The summary always covers everything; <paramref name="state"/>,
    /// <paramref name="repoId"/>, <paramref name="severity"/> and <paramref name="check"/> narrow the list.
    /// </summary>
    [HttpGet]
    public async Task<AdminIssuesResponse> List(
        [FromQuery] IssueState state = IssueState.Open,
        [FromQuery] int? repoId = null,
        [FromQuery] Severity? severity = null,
        [FromQuery] string? check = null,
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        CancellationToken ct = default)
    {
        var names = checkers.ToDictionary(c => c.Key, c => c.Name);
        var all = await db.Issues.Include(i => i.Repository).ToListAsync(ct);

        // Issues of a repository that is not scanned any more are not part of the picture: they are neither counted nor
        // listed, but they are not deleted or closed either, so they come back if scanning is turned on again.
        var scanned = all.Where(i => i.Repository.IsTracked).ToList();

        // "Active" issues are open and not ignored. Those are what the counts are about.
        var since = clock.GetUtcNow().AddDays(-30);
        var summary = new IssuesSummaryDto(
            Open: scanned.Count(IsActive),
            Critical: scanned.Count(i => IsActive(i) && i.Severity == Severity.Critical),
            Warning: scanned.Count(i => IsActive(i) && i.Severity == Severity.Warning),
            Info: scanned.Count(i => IsActive(i) && i.Severity == Severity.Info),
            ClosedLast30Days: scanned.Count(i => i.ClosedAt is not null && i.ClosedAt >= since),
            Ignored: scanned.Count(i => i.ClosedAt is null && i.IgnoredAt is not null));

        // Asking for one repository shows its issues even if it is not scanned, so the choice in the list is never empty.
        var scope = repoId is null ? scanned : all;

        var filtered = scope.Where(i =>
            (state == IssueState.All || state switch
            {
                IssueState.Open => IsActive(i),
                IssueState.Ignored => i.ClosedAt is null && i.IgnoredAt is not null,
                _ => i.ClosedAt is not null,
            }) &&
            (repoId is null || i.RepositoryId == repoId) &&
            (severity is null || i.Severity == severity) &&
            (string.IsNullOrEmpty(check) || i.CheckerKey == check));

        // Most relevant first: open ones by severity then age, closed ones by how recently they were fixed.
        var ordered = state == IssueState.Closed
            ? filtered.OrderByDescending(i => i.ClosedAt)
            : filtered.OrderBy(i => i.ClosedAt is not null).ThenByDescending(i => i.Severity).ThenByDescending(i => i.OpenedAt);

        var list = ordered.ToList();
        var items = list
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => ToDto(i, names))
            .ToList();

        return new AdminIssuesResponse(summary, items, list.Count, page, pageSize, githubIssues.IsConfigured, fixWriter.IsConfigured);
    }

    /// <summary>
    /// The text a GitHub issue would be created with, for the admin to read and change before it is posted.
    /// Nothing is sent to GitHub.
    /// </summary>
    [HttpGet("{id:int}/github/draft")]
    public async Task<ActionResult<GitHubIssueDraftDto>> Draft(int id, CancellationToken ct)
    {
        var result = await gitHubIssueService.DraftAsync(id, ct);

        if (Refused(result) is { } refusal)
            return refusal;

        return new GitHubIssueDraftDto(result.Draft!.Title, result.Draft.Body);
    }

    /// <summary>
    /// Ignores an issue, or stops ignoring it. An ignored issue is left out of every list and count and is not opened
    /// again by the next scan. It does not change the repository's score: to stop scoring a check, switch it off for
    /// that repository under Rules. Only an open issue can be ignored.
    /// </summary>
    [HttpPut("{id:int}/ignored")]
    public async Task<ActionResult<AdminIssueDto>> SetIgnored(int id, SetIgnoredDto request, CancellationToken ct)
    {
        var issue = await db.Issues.Include(i => i.Repository).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (issue is null)
            return NotFound();

        if (request.Ignored == true)
        {
            if (issue.ClosedAt is not null)
                return Problem(title: "Already fixed", detail: "This problem has been fixed, so there is nothing to ignore.", statusCode: StatusCodes.Status409Conflict);

            // Ignoring twice keeps the first time.
            issue.IgnoredAt ??= clock.GetUtcNow();
        }
        else
        {
            issue.IgnoredAt = null;
        }

        await db.SaveChangesAsync(ct);
        return ToDto(issue, checkers.ToDictionary(c => c.Key, c => c.Name));
    }

    /// <summary>Open and not ignored.</summary>
    private static bool IsActive(Issue issue) => issue.ClosedAt is null && issue.IgnoredAt is null;

    /// <summary>
    /// Creates a real issue on the repository's GitHub page from one of the app's issues, with the text the admin
    /// saw and possibly changed (leave it out for the default). Does it at most once: asking again (a double
    /// click, a second tab) returns the issue that already exists instead of making another.
    /// </summary>
    [HttpPost("{id:int}/github")]
    public async Task<ActionResult<AdminIssueDto>> CreateOnGitHub(int id, [FromBody] CreateGitHubIssueDto? request, CancellationToken ct)
    {
        // "   " passes the length check but GitHub would refuse it, so say so here rather than after a round trip.
        if (request?.Title is not null && string.IsNullOrWhiteSpace(request.Title))
        {
            ModelState.AddModelError(nameof(CreateGitHubIssueDto.Title), "The title cannot be blank.");
            return ValidationProblem(ModelState);
        }

        GitHubIssueResult result;
        try
        {
            result = await gitHubIssueService.CreateAsync(id, request?.Title?.Trim(), request?.Body, ct);
        }
        catch (GitHubIssueException ex)
        {
            return Problem(title: "GitHub could not create the issue", detail: $"{ex.Message} Nothing was saved.", statusCode: StatusCodes.Status502BadGateway);
        }

        // An issue that already exists is not an error here: the second of two clicks just gets the first one's answer.
        if (result.Outcome == GitHubIssueOutcome.AlreadyExists)
            return ToDto(result.Issue!, checkers.ToDictionary(c => c.Key, c => c.Name));

        if (Refused(result) is { } refusal)
            return refusal;

        return ToDto(result.Issue!, checkers.ToDictionary(c => c.Key, c => c.Name));
    }

    /// <summary>
    /// The fix the app would suggest for an issue: the exact files, a description if that is what is missing, and the
    /// pull request text. Read-only, and it needs no token that can write.
    /// </summary>
    [HttpGet("{id:int}/fix")]
    public async Task<ActionResult<FixPreviewDto>> Fix(int id, CancellationToken ct)
    {
        FixPreview preview;
        try
        {
            preview = await fixPullRequests.PreviewAsync(id, ct);
        }
        catch (GitHubFixException ex)
        {
            return Problem(title: "Could not prepare the fix", detail: ex.Message, statusCode: StatusCodes.Status502BadGateway);
        }

        if (preview.Outcome == FixOutcome.NotFound)
            return NotFound();
        if (preview.Outcome == FixOutcome.AlreadyFixed)
            return Problem(title: "Already fixed", detail: "This problem has been fixed, so there is nothing to suggest.", statusCode: StatusCodes.Status409Conflict);
        if (preview.Outcome == FixOutcome.Ignored)
            return Problem(title: "Ignored", detail: "This issue is ignored. Stop ignoring it first if you want a suggested fix.", statusCode: StatusCodes.Status409Conflict);

        var suggestion = preview.Suggestion!;
        var issue = preview.Issue!;
        var canOpen = fixWriter.IsConfigured && suggestion.Files.Any(f => f.CanCommit) && issue.PullRequestNumber is null;

        return new FixPreviewDto(
            suggestion.Available, suggestion.Reason, suggestion.Summary,
            suggestion.Files.Select(f => new FixFileDto(f.Path, f.Action, f.Content, f.Explanation, f.CanCommit)).ToList(),
            suggestion.SuggestedDescription,
            preview.Draft is null ? null : new PullRequestDraftDto(preview.Draft.Title, preview.Draft.Body, preview.Draft.Branch),
            canOpen, issue.PullRequestNumber, PullRequestUrl(issue.Repository, issue.PullRequestNumber));
    }

    /// <summary>
    /// Opens the suggested fix as a DRAFT pull request on a new branch, with the text the admin saw and possibly
    /// changed. It never touches the default branch and never merges; a draft cannot be merged on GitHub until its
    /// owner marks it ready. Does it at most once: asking again returns the pull request that already exists.
    /// </summary>
    [HttpPost("{id:int}/fix/pull-request")]
    public async Task<ActionResult<PullRequestDto>> OpenPullRequest(int id, [FromBody] OpenPullRequestDto? request, CancellationToken ct)
    {
        if (request?.Title is not null && string.IsNullOrWhiteSpace(request.Title))
        {
            ModelState.AddModelError(nameof(OpenPullRequestDto.Title), "The title cannot be blank.");
            return ValidationProblem(ModelState);
        }

        // A JSON list can hold nulls, which the validation attributes do not look inside.
        if (request?.Files is not null && request.Files.Any(f => f is null))
        {
            ModelState.AddModelError(nameof(OpenPullRequestDto.Files), "Every file needs a path, an action and content.");
            return ValidationProblem(ModelState);
        }

        var edit = request is null
            ? null
            : new PullRequestEdit(request.Title, request.Body, request.Files?.Select(f => new PullRequestFileEdit(f.Path, f.Action!.Value, f.Content)).ToList());

        PullRequestResult result;
        try
        {
            result = await fixPullRequests.OpenAsync(id, edit, ct);
        }
        catch (GitHubFixException ex)
        {
            return Problem(title: "GitHub could not open the pull request", detail: $"{ex.Message} Nothing was opened.", statusCode: StatusCodes.Status502BadGateway);
        }

        return result.Outcome switch
        {
            FixOutcome.Ok or FixOutcome.AlreadyExists => new PullRequestDto(
                result.Issue!.PullRequestNumber!.Value, PullRequestUrl(result.Issue.Repository, result.Issue.PullRequestNumber)!),
            FixOutcome.NotFound => NotFound(),
            FixOutcome.NotConfigured => Problem(
                title: "Opening pull requests is not set up",
                detail: "Set GitHub:FixesToken to a token that has Contents and Pull requests read and write on your repositories.",
                statusCode: StatusCodes.Status400BadRequest),
            FixOutcome.AlreadyFixed => Problem(title: "Already fixed", detail: "This problem has been fixed, so there is nothing to change.", statusCode: StatusCodes.Status409Conflict),
            FixOutcome.Ignored => Problem(title: "Ignored", detail: "This issue is ignored. Stop ignoring it first if you want to open a fix.", statusCode: StatusCodes.Status409Conflict),
            FixOutcome.NoFix => Problem(title: "Nothing to open", detail: result.Detail, statusCode: StatusCodes.Status409Conflict),
            FixOutcome.Conflict => Problem(title: "The repository changed", detail: result.Detail, statusCode: StatusCodes.Status409Conflict),
            _ => Problem(title: "Those files cannot be used", detail: result.Detail, statusCode: StatusCodes.Status400BadRequest),
        };
    }

    /// <summary>The response for an issue that cannot be created on GitHub, or null when it can.</summary>
    private ActionResult? Refused(GitHubIssueResult result) => result.Outcome switch
    {
        GitHubIssueOutcome.NotFound => NotFound(),
        GitHubIssueOutcome.NotConfigured => Problem(
            title: "Creating GitHub issues is not set up",
            detail: "Set GitHub:IssuesToken to a token that has Issues read and write on your repositories.",
            statusCode: StatusCodes.Status400BadRequest),
        GitHubIssueOutcome.Ignored => Problem(
            title: "Ignored",
            detail: "This issue is ignored. Stop ignoring it first if you want to report it.",
            statusCode: StatusCodes.Status409Conflict),
        GitHubIssueOutcome.AlreadyFixed => Problem(
            title: "Already fixed",
            detail: "This problem has been fixed, so there is nothing to report.",
            statusCode: StatusCodes.Status409Conflict),
        GitHubIssueOutcome.AlreadyExists => Problem(
            title: "Already on GitHub",
            detail: $"This issue was already created on GitHub as #{result.Issue!.GitHubIssueNumber}.",
            statusCode: StatusCodes.Status409Conflict),
        _ => null,
    };

    private AdminIssueDto ToDto(Issue i, Dictionary<string, string> checkNames) => new(
        i.Id, i.RepositoryId, i.Repository.Name, i.CheckerKey, checkNames.GetValueOrDefault(i.CheckerKey, i.CheckerKey),
        i.Severity, i.Title, i.OpenedAt, i.ClosedAt, i.IgnoredAt, i.Repository.IsTracked,
        i.GitHubIssueNumber, GitHubIssueService.UrlFor(i.Repository, i.GitHubIssueNumber),
        IsActive(i) && fixService.CanSuggest(i.Code),
        i.PullRequestNumber, PullRequestUrl(i.Repository, i.PullRequestNumber));

    private static string? PullRequestUrl(Repository repository, int? number) =>
        number is null ? null : $"{repository.HtmlUrl.TrimEnd('/')}/pull/{number}";
}

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Fixes;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

public enum GitHubIssueOutcome
{
    /// <summary>A new issue now exists on GitHub.</summary>
    Created,

    /// <summary>A draft was prepared. Nothing was sent to GitHub.</summary>
    Drafted,

    /// <summary>One was created earlier, so nothing more was done.</summary>
    AlreadyExists,
    NotFound,

    /// <summary>The problem is already fixed, so there is nothing to report.</summary>
    AlreadyFixed,

    /// <summary>The admin chose to ignore this issue, so it is not offered for reporting.</summary>
    Ignored,
    NotConfigured,
}

/// <summary>The text of an issue as it will be posted.</summary>
public record GitHubIssueDraft(string Title, string Body);

public record GitHubIssueResult(GitHubIssueOutcome Outcome, Issue? Issue, GitHubIssueDraft? Draft = null);

/// <summary>Turns one of the app's issues into a real issue on the repository's GitHub page, at most once.</summary>
public class GitHubIssueService(
    AppDbContext db,
    IGitHubIssueWriter writer,
    IEnumerable<IChecker> checkers,
    FixService fixes,
    ILogger<GitHubIssueService> log)
{
    /// <summary>GitHub's own limits for an issue's title and body.</summary>
    public const int MaxTitleLength = 256;
    public const int MaxBodyLength = 65536;

    /// <summary>
    /// One creation at a time. Creating is rare and done by one person, so this costs nothing, and it is what
    /// makes a double click (or two tabs) create a single issue instead of two.
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// The default text for an issue, exactly what would be posted if the admin changes nothing. Nothing is sent
    /// to GitHub. Anything that stops an issue being created (fixed, already created, not set up) is reported here too.
    /// </summary>
    public async Task<GitHubIssueResult> DraftAsync(int issueId, CancellationToken ct = default)
    {
        if (!writer.IsConfigured)
            return new GitHubIssueResult(GitHubIssueOutcome.NotConfigured, null);

        var issue = await db.Issues.Include(i => i.Repository).FirstOrDefaultAsync(i => i.Id == issueId, ct);
        if (Refusal(issue) is { } refusal)
            return refusal;

        return new GitHubIssueResult(GitHubIssueOutcome.Drafted, issue, await DefaultTextAsync(issue!, ct));
    }

    /// <param name="title">The title to post, or null for the default.</param>
    /// <param name="body">The body to post, or null for the default. An empty body is posted as empty.</param>
    /// <exception cref="GitHubIssueException">GitHub refused or could not be reached. Nothing was stored.</exception>
    public async Task<GitHubIssueResult> CreateAsync(int issueId, string? title = null, string? body = null, CancellationToken ct = default)
    {
        if (!writer.IsConfigured)
            return new GitHubIssueResult(GitHubIssueOutcome.NotConfigured, null);

        await Gate.WaitAsync(ct);
        try
        {
            // Read after taking the gate, so a request that waited sees the issue number the one before it saved.
            var issue = await db.Issues.Include(i => i.Repository).FirstOrDefaultAsync(i => i.Id == issueId, ct);
            if (Refusal(issue) is { } refusal)
                return refusal;

            var text = await DefaultTextAsync(issue!, ct);
            var created = await writer.CreateAsync(issue!.Repository.Name, title ?? text.Title, body ?? text.Body, ct);

            issue.GitHubIssueNumber = created.Number;
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                // The issue exists on GitHub but the app could not remember it. Say so loudly: a retry would duplicate it.
                log.LogError(ex, "GitHub issue #{Number} was created for issue {IssueId} but could not be saved", created.Number, issue.Id);
                throw;
            }

            return new GitHubIssueResult(GitHubIssueOutcome.Created, issue);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Why this issue cannot be created on GitHub, or null when it can.</summary>
    private static GitHubIssueResult? Refusal(Issue? issue) => issue switch
    {
        null => new GitHubIssueResult(GitHubIssueOutcome.NotFound, null),
        { GitHubIssueNumber: not null } => new GitHubIssueResult(GitHubIssueOutcome.AlreadyExists, issue),
        { ClosedAt: not null } => new GitHubIssueResult(GitHubIssueOutcome.AlreadyFixed, issue),
        { IgnoredAt: not null } => new GitHubIssueResult(GitHubIssueOutcome.Ignored, issue),
        _ => null,
    };

    private async Task<GitHubIssueDraft> DefaultTextAsync(Issue issue, CancellationToken ct)
    {
        var message = await LatestMessageAsync(issue, ct);
        var checkName = checkers.FirstOrDefault(c => c.Key == issue.CheckerKey)?.Name ?? issue.CheckerKey;

        var body = BuildBody(issue, checkName, message, await SuggestedFixAsync(issue, ct));
        return new GitHubIssueDraft(issue.Title, body);
    }

    /// <summary>
    /// The suggested fix as Markdown, or nothing. It is a bonus for the issue text: if GitHub cannot be read right
    /// now, the issue is still written and can still be created, only without the suggestion.
    /// </summary>
    private async Task<string?> SuggestedFixAsync(Issue issue, CancellationToken ct)
    {
        try
        {
            var markdown = FixService.ToMarkdown((await fixes.SuggestAsync(issue, ct)).Suggestion);
            return markdown.Length == 0 ? null : markdown;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Left the suggested fix out of the text for issue {IssueId}", issue.Id);
            return null;
        }
    }

    /// <summary>The wording of the most recent failing result for this problem, which says more than the title.</summary>
    private Task<string?> LatestMessageAsync(Issue issue, CancellationToken ct) =>
        db.CheckResults
            .Where(c => c.ScanResult.RepositoryId == issue.RepositoryId && c.CheckerKey == issue.CheckerKey && c.Code == issue.Code)
            .OrderByDescending(c => c.ScanResult.ScannedAt)
            .Select(c => c.Message)
            .FirstOrDefaultAsync(ct);

    /// <summary>Markdown for the GitHub issue. Only what the checker found: no scores, no other repositories.</summary>
    public static string BuildBody(Issue issue, string checkName, string? message, string? suggestedFix = null)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(message) && message != issue.Title)
        {
            lines.Add(message.Trim());
            lines.Add("");
        }

        lines.Add($"- **Check:** {checkName} (`{issue.Code}`)");
        lines.Add($"- **Severity:** {issue.Severity}");
        lines.Add($"- **First found:** {issue.OpenedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        lines.Add("");

        // The suggestion is a bonus: it goes in only if the whole text stays within what GitHub accepts.
        if (suggestedFix is not null)
        {
            var withFix = string.Join("\n", [.. lines, suggestedFix, ""]);
            if (withFix.Length < MaxBodyLength - 500)
            {
                lines.Add(suggestedFix);
                lines.Add("");
            }
        }

        lines.Add("---");
        lines.Add("Opened from RepoHealth Monitor. It is not kept in sync with the monitor, so close it here once the problem is fixed.");

        return string.Join("\n", lines);
    }

    /// <summary>Where the created issue lives on GitHub, or null if there is none.</summary>
    public static string? UrlFor(Repository repository, int? number) =>
        number is null ? null : $"{repository.HtmlUrl.TrimEnd('/')}/issues/{number}";
}

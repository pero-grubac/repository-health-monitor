using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Fixes;

public enum FixOutcome
{
    /// <summary>A draft pull request was opened, or the preview was prepared.</summary>
    Ok,

    /// <summary>A pull request was opened for this issue earlier, so nothing more was done.</summary>
    AlreadyExists,
    NotFound,
    AlreadyFixed,

    /// <summary>The admin chose to ignore this issue, so no fix is offered for it.</summary>
    Ignored,
    NotConfigured,

    /// <summary>There is nothing the app can suggest for this repository.</summary>
    NoFix,

    /// <summary>The repository changed since the suggestion was made, so the files no longer fit.</summary>
    Conflict,

    /// <summary>The files sent are not ones the suggestion contains, or their content is not acceptable.</summary>
    InvalidFiles,
}

/// <summary>The text of a pull request as the app would open it.</summary>
public record PullRequestDraft(string Title, string Body, string Branch);

public record FixPreview(FixOutcome Outcome, Issue? Issue, FixSuggestion? Suggestion, PullRequestDraft? Draft, string? Detail = null);

/// <summary>What the admin wants opened: the text they saw, possibly changed. Anything left out is the default.</summary>
public record PullRequestEdit(string? Title, string? Body, IReadOnlyList<PullRequestFileEdit>? Files);

/// <param name="Action">What the admin was shown for this file. If the repository has changed since, it no longer matches.</param>
public record PullRequestFileEdit(string Path, FixAction Action, string Content);

public record PullRequestResult(FixOutcome Outcome, Issue? Issue, string? Detail = null);

/// <summary>Shows the fix for an issue, and opens it as a draft pull request when the admin says so.</summary>
public class FixPullRequestService(
    AppDbContext db,
    FixService fixes,
    IGitHubFixWriter writer,
    ILogger<FixPullRequestService> log)
{
    public const int MaxTitleLength = 256;
    public const int MaxBodyLength = 65536;
    public const int MaxFileLength = 200_000;

    /// <summary>One pull request at a time: what makes a double click open one pull request, not two.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// The suggested files and the pull request text, for the admin to read and change. Nothing is written to GitHub,
    /// and no fixes token is needed to look.
    /// </summary>
    /// <exception cref="GitHubFixException">The repository could not be read from GitHub.</exception>
    public async Task<FixPreview> PreviewAsync(int issueId, CancellationToken ct = default)
    {
        var issue = await db.Issues.Include(i => i.Repository).FirstOrDefaultAsync(i => i.Id == issueId, ct);
        if (issue is null)
            return new FixPreview(FixOutcome.NotFound, null, null, null);
        if (issue.ClosedAt is not null)
            return new FixPreview(FixOutcome.AlreadyFixed, issue, null, null);
        if (issue.IgnoredAt is not null)
            return new FixPreview(FixOutcome.Ignored, issue, null, null);

        var (suggestion, _) = await fixes.SuggestAsync(issue, ct);
        // A pull request only makes sense when at least one file may be committed (workflow files are shown, never committed).
        var draft = suggestion.Files.Any(f => f.CanCommit) ? DefaultDraft(issue, suggestion) : null;
        return new FixPreview(FixOutcome.Ok, issue, suggestion, draft);
    }

    /// <exception cref="GitHubFixException">GitHub refused or could not be reached. Nothing was opened or stored.</exception>
    public async Task<PullRequestResult> OpenAsync(int issueId, PullRequestEdit? edit, CancellationToken ct = default)
    {
        if (!writer.IsConfigured)
            return new PullRequestResult(FixOutcome.NotConfigured, null);

        await Gate.WaitAsync(ct);
        try
        {
            // Read after taking the gate, so a request that waited sees the number the one before it saved.
            var issue = await db.Issues.Include(i => i.Repository).FirstOrDefaultAsync(i => i.Id == issueId, ct);
            if (issue is null)
                return new PullRequestResult(FixOutcome.NotFound, null);
            if (issue.PullRequestNumber is not null)
                return new PullRequestResult(FixOutcome.AlreadyExists, issue);
            if (issue.ClosedAt is not null)
                return new PullRequestResult(FixOutcome.AlreadyFixed, issue);
            if (issue.IgnoredAt is not null)
                return new PullRequestResult(FixOutcome.Ignored, issue);

            var (suggestion, context) = await fixes.SuggestAsync(issue, ct);
            if (!suggestion.Available || suggestion.Files.Count == 0 || context is null)
                return new PullRequestResult(FixOutcome.NoFix, issue, suggestion.Reason ?? "There is nothing to put in a pull request.");
            if (!suggestion.Files.Any(f => f.CanCommit))
            {
                return new PullRequestResult(FixOutcome.NoFix, issue,
                    "This fix is a workflow file, and this app never writes under .github/ because workflows run with your repository's secrets. Copy it and add it yourself on GitHub.");
            }

            var composed = Compose(suggestion, context, edit?.Files);
            if (composed.Problem is not null)
                return new PullRequestResult(composed.Outcome, issue, composed.Problem);

            var defaults = DefaultDraft(issue, suggestion);
            var title = edit?.Title?.Trim() ?? defaults.Title;
            var body = edit?.Body ?? defaults.Body;

            var opened = await writer.OpenDraftAsync(
                new DraftPullRequestRequest(issue.Repository.Name, defaults.Branch, title, title, body, composed.Files), ct);

            issue.PullRequestNumber = opened.Number;
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                // The pull request exists on GitHub but the app could not remember it. Say so loudly: a retry would open another.
                log.LogError(ex, "Pull request #{Number} was opened for issue {IssueId} but could not be saved", opened.Number, issue.Id);
                throw;
            }

            return new PullRequestResult(FixOutcome.Ok, issue);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Turns the files the admin sent into the complete files to commit. Only the suggested paths are accepted, a
    /// new file must really be new, and an addition is put after the file's current content, so nothing that is
    /// already in a file is ever replaced.
    /// </summary>
    private static (FixOutcome Outcome, string? Problem, IReadOnlyList<PullRequestFile> Files) Compose(
        FixSuggestion suggestion, FixContext context, IReadOnlyList<PullRequestFileEdit>? edits)
    {
        var chosen = edits is null
            ? suggestion.Files.Where(f => f.CanCommit).Select(f => (File: f, Text: f.Content)).ToList()
            : new List<(FixFile File, string Text)>();

        if (edits is not null)
        {
            if (edits.Count == 0)
                return (FixOutcome.InvalidFiles, "Choose at least one file.", []);

            foreach (var edit in edits)
            {
                var match = suggestion.Files.FirstOrDefault(f => f.Path == edit.Path);
                if (match is null)
                    return (FixOutcome.InvalidFiles, $"\"{edit.Path}\" is not one of the files this fix suggests.", []);
                if (!match.CanCommit)
                    return (FixOutcome.InvalidFiles, $"\"{edit.Path}\" is under .github/, which this app never writes to. Copy it and add it yourself.", []);
                if (chosen.Any(c => c.File.Path == edit.Path))
                    return (FixOutcome.InvalidFiles, $"\"{edit.Path}\" was sent twice.", []);
                if (match.Action != edit.Action)
                {
                    // The admin saw a new file but it is now an addition (or the other way round): the repository changed underneath them.
                    return (FixOutcome.Conflict, $"{edit.Path} changed on GitHub since the suggestion was shown. Reload the suggestion.", []);
                }
                chosen.Add((match, edit.Content));
            }
        }

        var files = new List<PullRequestFile>();
        foreach (var (file, text) in chosen)
        {
            if (string.IsNullOrWhiteSpace(text))
                return (FixOutcome.InvalidFiles, $"\"{file.Path}\" is empty.", []);
            if (text.Length > MaxFileLength)
                return (FixOutcome.InvalidFiles, $"\"{file.Path}\" is longer than {MaxFileLength:N0} characters.", []);

            if (file.Action == FixAction.Create)
            {
                if (context.FilePaths.Contains(file.Path, StringComparer.OrdinalIgnoreCase))
                    return (FixOutcome.Conflict, $"{file.Path} exists now, so it cannot be created. Reload the suggestion.", []);

                files.Add(new PullRequestFile(file.Path, EndWithNewline(text.Replace("\r\n", "\n"))));
                continue;
            }

            var existing = ExistingContent(file.Path, context);
            if (existing is null)
                return (FixOutcome.Conflict, $"{file.Path} is no longer there, so nothing can be added to it. Reload the suggestion.", []);

            files.Add(new PullRequestFile(file.Path, AppendTo(existing, text)));
        }

        return (FixOutcome.Ok, null, files);
    }

    /// <summary>The current content of a file that is only ever added to.</summary>
    private static string? ExistingContent(string path, FixContext context) =>
        path == context.ReadmePath ? context.ReadmeContent
        : path == ".gitignore" ? context.GitignoreContent
        : null;

    /// <summary>
    /// <paramref name="existing"/> with <paramref name="addition"/> after it, separated by a blank line and in the file's
    /// own line-ending style. The result always starts with the existing content, unchanged.
    /// </summary>
    public static string AppendTo(string existing, string addition)
    {
        var crlf = existing.Contains("\r\n");
        var newline = crlf ? "\r\n" : "\n";

        var separator = existing.EndsWith('\n') ? newline : newline + newline;
        if (existing.Length == 0)
            separator = "";

        var text = addition.Replace("\r\n", "\n").TrimEnd('\n') + "\n";
        var result = existing + separator + (crlf ? text.Replace("\n", "\r\n") : text);

        // A guarantee, not an expectation: nothing that was in the file may be lost or changed.
        if (!result.StartsWith(existing, StringComparison.Ordinal))
            throw new InvalidOperationException("An addition must keep the file's existing content unchanged.");

        return result;
    }

    private static string EndWithNewline(string text) => text.EndsWith('\n') ? text : text + "\n";

    private static PullRequestDraft DefaultDraft(Issue issue, FixSuggestion suggestion)
    {
        var title = $"Fix: {issue.Title}";
        if (title.Length > MaxTitleLength)
            title = title[..(MaxTitleLength - 1)] + "…";

        var lines = new List<string> { suggestion.Summary, "", "Changes:" };
        lines.AddRange(suggestion.Files.Where(f => f.CanCommit).Select(f => $"- `{f.Path}` ({(f.Action == FixAction.Create ? "new file" : "added to the end")})"));
        lines.Add("");
        if (issue.GitHubIssueNumber is { } number)
        {
            lines.Add($"Closes #{number}");
            lines.Add("");
        }
        lines.Add("---");
        lines.Add("Opened as a **draft** by RepoHealth Monitor, from templates. Review the changes, then mark it ready for review and merge it yourself. Nothing is merged automatically.");

        return new PullRequestDraft(title, string.Join("\n", lines), FixBranch.Prefix + "fix-" + issue.CheckerKey);
    }
}

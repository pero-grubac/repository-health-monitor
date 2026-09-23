using System.Text;
using System.Text.RegularExpressions;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Fixes;

/// <summary>A suggestion together with the repository state it was worked out from.</summary>
public record FixResult(FixSuggestion Suggestion, FixContext? Context);

/// <summary>
/// Suggests a fix for a failing check. It looks at the repository as it is on GitHub right now, not at the scan
/// that raised the issue, so a suggestion never proposes something that has since been done.
/// </summary>
public partial class FixService(
    IGitHubClient github,
    RuleService rules,
    IEnumerable<IFixer> fixers,
    ILogger<FixService> log)
{
    /// <summary>Whether there is a fixer for this check code. It says nothing about whether it can help this repository.</summary>
    public bool CanSuggest(string code) => fixers.Any(f => f.Codes.Contains(code));

    /// <exception cref="GitHubFixException">The repository could not be read from GitHub.</exception>
    public async Task<FixResult> SuggestAsync(Issue issue, CancellationToken ct = default)
    {
        var fixer = fixers.FirstOrDefault(f => f.Codes.Contains(issue.Code));
        if (fixer is null)
            return new FixResult(FixSuggestion.Unavailable(NoFixerReason(issue.CheckerKey)), null);

        var context = await LoadContextAsync(issue, ct);
        return new FixResult(fixer.Suggest(issue.Code, context), context);
    }

    private async Task<FixContext> LoadContextAsync(Issue issue, CancellationToken ct)
    {
        var repository = issue.Repository;
        try
        {
            var info = (await github.GetRepositoriesAsync(ct)).FirstOrDefault(r => r.Id == repository.GitHubId)
                ?? throw new GitHubFixException($"{repository.Name} was not found on GitHub. It may have been renamed, deleted or made private.");
            var data = await github.GetRepositoryDataAsync(info, ct);

            var global = await rules.GetGlobalAsync(ct);
            var overrides = await rules.GetOverridesAsync(ct);
            var applicable = overrides.GetValueOrDefault(repository.Id) ?? global;

            return new FixContext(
                info.Name, info.HtmlUrl, info.DefaultBranch, info.Description, info.Language, info.LicenseSpdxId,
                data.FilePaths, ReadmePathOf(data.FilePaths), data.ReadmeContent, data.GitignoreContent,
                applicable.RequiredReadmeSections, applicable.MinReadmeLength, MultipleReadmes: ReadmeCount(data.FilePaths) > 1);
        }
        catch (GitHubFixException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Could not read {Repository} from GitHub to suggest a fix", repository.Name);
            throw new GitHubFixException($"Could not read {repository.Name} from GitHub. Try again in a moment.", ex);
        }
    }

    /// <summary>The README at the root of the repository, preferring README.md.</summary>
    private static string? ReadmePathOf(IReadOnlyList<string> paths) =>
        paths.Where(p => ProjectDetector.IsAtRoot(p) && ReadmeName().IsMatch(p))
            .OrderBy(p => p.Equals("README.md", StringComparison.Ordinal) ? 0 : 1).ThenBy(p => p, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>The READMEs GitHub looks for: at the top of the repository, in .github/, or in docs/.</summary>
    public static int ReadmeCount(IReadOnlyList<string> paths) => paths.Count(p => AnyReadmeName().IsMatch(p));

    private static string NoFixerReason(string checkKey) => checkKey switch
    {
        "license" => "Choosing a license is a legal decision that only you can make, so no license is suggested. GitHub's \"Add file, Choose a license template\" helps.",
        "tests" => "Tests depend on what the project does, so none can be suggested from a template.",
        "activity" => "A repository becomes active again by working on it, which no file can do for you.",
        _ => "There is no suggestion for this kind of problem.",
    };

    /// <summary>
    /// The suggestion as Markdown, for the text of a GitHub issue. Code fences are made longer than any run of
    /// backticks inside the content, so a README containing a code block cannot break out of its own fence.
    /// </summary>
    public static string ToMarkdown(FixSuggestion suggestion)
    {
        if (!suggestion.Available || (suggestion.Files.Count == 0 && suggestion.SuggestedDescription is null))
            return "";

        var text = new StringBuilder("## Suggested fix\n\n");
        text.Append(suggestion.Summary).Append("\n\n");

        foreach (var file in suggestion.Files)
        {
            var how = file.Action == FixAction.Create ? "a new file" : "to add at the end of the file";
            text.Append($"**`{file.Path}`** ({how}):\n\n");

            var fence = new string('`', Math.Max(3, LongestBacktickRun(file.Content) + 1));
            text.Append(fence).Append(LanguageOf(file.Path)).Append('\n').Append(file.Content.TrimEnd('\n')).Append('\n').Append(fence).Append("\n\n");
        }

        if (suggestion.SuggestedDescription is not null)
            text.Append("Suggested repository description (set it under *About* on the repository page):\n\n> ").Append(suggestion.SuggestedDescription).Append("\n\n");

        text.Append("_Made from templates. Please review it before using it._");
        return text.ToString();
    }

    private static string LanguageOf(string path) =>
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? "markdown"
        : path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) ? "yaml"
        : "";

    private static int LongestBacktickRun(string text) =>
        BacktickRun().Matches(text).Select(m => m.Length).DefaultIfEmpty(0).Max();

    [GeneratedRegex(@"^readme(\.[^./]+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ReadmeName();

    [GeneratedRegex("`+")]
    private static partial Regex BacktickRun();

    [GeneratedRegex(@"^((\.github|docs)/)?readme(\.[^./]+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex AnyReadmeName();
}

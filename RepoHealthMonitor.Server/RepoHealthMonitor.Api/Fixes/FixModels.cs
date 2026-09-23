using System.Text.Json.Serialization;

namespace RepoHealthMonitor.Api.Fixes;

/// <summary>How a suggested file relates to the repository as it is now. Nothing is ever replaced or deleted.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FixAction
{
    /// <summary>A new file. The repository does not have it yet.</summary>
    Create,

    /// <summary>Text added to the end of a file that already exists. What is there now is kept as it is.</summary>
    Append,
}

/// <summary>
/// One file of a suggested fix. For <see cref="FixAction.Create"/>, <paramref name="Content"/> is the whole file;
/// for <see cref="FixAction.Append"/> it is only the text to add at the end.
/// </summary>
public record FixFile(string Path, FixAction Action, string Content, string Explanation)
{
    /// <summary>
    /// False for anything under <c>.github/</c>. A workflow file there runs with the repository's secrets, so the app never
    /// commits one, however the pull request is asked for: it is shown to be copied and added by hand. That keeps the fixes
    /// token free of GitHub's "Workflows" permission, and means nobody who gets hold of an admin session can use a pull
    /// request to run code in the repository.
    /// </summary>
    public bool CanCommit => !IsProtectedPath(Path);

    /// <summary>Whether a path is one the app must never write to.</summary>
    public static bool IsProtectedPath(string path)
    {
        var normal = path.Replace('\\', '/').TrimStart('/');
        return normal.Equals(".github", StringComparison.OrdinalIgnoreCase) || normal.StartsWith(".github/", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>What the app would suggest for one problem, built from plain templates (no AI).</summary>
public record FixSuggestion(
    bool Available,
    /// <summary>When nothing can be suggested, why, in a sentence for the admin.</summary>
    string? Reason,
    string Summary,
    IReadOnlyList<FixFile> Files,
    /// <summary>A repository description drawn from the README. It is a setting on GitHub, not a file, so it can only be copied.</summary>
    string? SuggestedDescription)
{
    public static FixSuggestion Unavailable(string reason) => new(false, reason, "", [], null);
}

/// <summary>Everything a fixer may look at: the repository as it is on GitHub right now, and the rules that apply to it.</summary>
public record FixContext(
    string RepositoryName,
    string HtmlUrl,
    string DefaultBranch,
    string? Description,
    string? Language,
    string? LicenseSpdxId,
    IReadOnlyList<string> FilePaths,
    /// <summary>The path of the README at the root, if there is one.</summary>
    string? ReadmePath,
    string? ReadmeContent,
    string? GitignoreContent,
    IReadOnlyList<string> RequiredReadmeSections,
    int MinReadmeLength,
    /// <summary>
    /// The repository has more than one README (at the top, in .github/ or in docs/). GitHub shows one of them and the README
    /// it hands over may not be the file a fix would write to, so nothing is added to a README automatically.
    /// </summary>
    bool MultipleReadmes = false);

/// <summary>Suggests the fix for one kind of failing check.</summary>
public interface IFixer
{
    /// <summary>The check codes this fixer knows how to fix, e.g. <c>readme.missing_sections</c>.</summary>
    IReadOnlyCollection<string> Codes { get; }

    FixSuggestion Suggest(string code, FixContext context);
}

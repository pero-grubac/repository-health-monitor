using System.Text.RegularExpressions;

namespace RepoHealthMonitor.Api.Fixes;

/// <summary>
/// Suggests a repository description drawn from the README's first sentence. The description is a setting on GitHub,
/// not a file, so this can only be shown and copied, never put in a pull request.
/// </summary>
public partial class DescriptionFixer : IFixer
{
    /// <summary>GitHub's own limit for a repository description.</summary>
    public const int MaxLength = 350;

    private const int MinLength = 10;

    public IReadOnlyCollection<string> Codes => ["description.missing"];

    public FixSuggestion Suggest(string code, FixContext context)
    {
        var text = FromReadme(context.ReadmeContent);
        return text is null
            ? FixSuggestion.Unavailable("There is no README text to draw a description from. Add a README first, or write one yourself.")
            : new FixSuggestion(true, null, "A description taken from the README's first line. Set it in the repository's settings on GitHub.", [], text);
    }

    /// <summary>
    /// How much of a README is looked at. A description comes from its first lines, so nothing needs the rest, and a README is
    /// text somebody else can write into (a pull request): a huge one must not be able to tie up the server.
    /// </summary>
    public const int MaxReadmeCharacters = 50_000;

    /// <summary>The longest line looked at. A single line of a hundred thousand brackets is not prose.</summary>
    public const int MaxLineCharacters = 2_000;

    private const int RegexTimeoutMilliseconds = 250;

    /// <summary>The first real sentence of the README with Markdown removed, or null when there is none.</summary>
    public static string? FromReadme(string? readme)
    {
        if (string.IsNullOrWhiteSpace(readme))
            return null;

        try
        {
            return Find(readme.Length > MaxReadmeCharacters ? readme[..MaxReadmeCharacters] : readme);
        }
        catch (RegexMatchTimeoutException)
        {
            return null; // text that takes that long to read is not a description
        }
    }

    private static string? Find(string readme)
    {
        var inFence = false;
        foreach (var raw in readme.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > MaxLineCharacters)
                line = line[..MaxLineCharacters];

            if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }
            if (inFence || line.Length == 0)
                continue;

            // Titles, badges, images, HTML, tables, lists and underlines are not a description of the project.
            if (line[0] is '#' or '!' or '<' or '|' or '-' or '*' or '=' or '+' || line.StartsWith("[!", StringComparison.Ordinal))
                continue;

            var clean = Plain(line.TrimStart('>', ' '));
            if (clean.Length < MinLength)
                continue;

            return Sentence(clean);
        }

        return null;
    }

    /// <summary>Links become their text, emphasis and code marks go, and spaces are tidied.</summary>
    private static string Plain(string line)
    {
        line = LinkRegex().Replace(line, "$1");
        line = line.Replace("`", "").Replace("**", "").Replace("__", "");
        var timeout = TimeSpan.FromMilliseconds(RegexTimeoutMilliseconds);
        line = Regex.Replace(line, @"(?<!\w)[*_]+(?=\S)|(?<=\S)[*_]+(?!\w)", "", RegexOptions.None, timeout);
        return Regex.Replace(line, @"\s+", " ", RegexOptions.None, timeout).Trim();
    }

    /// <summary>The first sentence, or the whole line if it has none, cut to GitHub's limit at a word boundary.</summary>
    private static string Sentence(string text)
    {
        var end = SentenceEndRegex().Match(text);
        if (end.Success && end.Index + 1 >= MinLength)
            text = text[..(end.Index + 1)];

        if (text.Length <= MaxLength)
            return text;

        var cut = text[..(MaxLength - 1)];
        var space = cut.LastIndexOf(' ');
        return (space > MaxLength / 2 ? cut[..space] : cut).TrimEnd(',', ';', ':', ' ') + "…";
    }

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)", RegexOptions.None, RegexTimeoutMilliseconds)]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"[.!?](?=\s|$)", RegexOptions.None, RegexTimeoutMilliseconds)]
    private static partial Regex SentenceEndRegex();
}

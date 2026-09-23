using System.Text.RegularExpressions;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

public partial class ReadmeChecker : IChecker
{
    /// <summary>Heading keywords that satisfy each required section (English and local names).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> SectionKeywords = new Dictionary<string, string[]>
    {
        ["description"] = ["about", "description", "overview", "introduction", "opis"],
        ["installation"] = ["install", "setup", "set up", "getting started", "instalacij"],
        ["usage"] = ["usage", "example", "quick start", "quickstart", "how to", "run", "upotreb", "korišć", "koristi"],
        ["license"] = ["license", "licence", "licenc"],
    };

    // Existing README: 20%, long enough: 20%, required sections: the remaining 60% split evenly.
    private const double ExistsShare = 0.2;
    private const double LengthShare = 0.2;
    private const int MinIntroLength = 40;

    public string Key => "readme";
    public string Name => "README";
    public CheckDefaults Defaults => new(25, Severity.Critical);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules)
    {
        var content = repo.ReadmeContent;
        if (string.IsNullOrWhiteSpace(content))
            return new CheckOutcome(0, "readme.missing", "No README file found");

        var ratio = ExistsShare;

        var longEnough = content.Trim().Length >= rules.MinReadmeLength;
        if (longEnough) ratio += LengthShare;

        var required = rules.RequiredReadmeSections;
        var missing = MissingSections(content, required);
        if (required.Count == 0)
            ratio += 1 - ExistsShare - LengthShare;
        else
            ratio += (1 - ExistsShare - LengthShare) * (required.Count - missing.Count) / required.Count;

        if (!longEnough)
            return new CheckOutcome(ratio, "readme.too_short",
                $"README is too short, minimum {rules.MinReadmeLength} characters required");
        if (missing.Count > 0)
            return new CheckOutcome(ratio, "readme.missing_sections",
                $"README is missing sections: {string.Join(", ", missing)}");

        return new CheckOutcome(1, "readme.ok", "README is complete");
    }

    /// <summary>The required sections a README does not have, in the order given. Shared with the auto-fix suggestions.</summary>
    public static List<string> MissingSections(string content, IEnumerable<string> required) =>
        required.Where(s => !HasSection(content, s)).ToList();

    /// <summary>
    /// How much of a README is searched for headings. A README is text anybody who can send a pull request can write into, so a
    /// huge one must not be able to tie up a scan; headings come near the top anyway.
    /// </summary>
    public const int MaxSearchedCharacters = 500_000;

    private const int RegexTimeoutMilliseconds = 1_000;

    private static bool HasSection(string content, string section)
    {
        if (!SectionKeywords.TryGetValue(section, out var keywords))
            return false;

        if (content.Length > MaxSearchedCharacters)
            content = content[..MaxSearchedCharacters];

        try
        {
            var headings = HeadingRegex().Matches(content).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();
            if (headings.Any(h => keywords.Any(h.Contains)))
                return true;

            // Most READMEs describe the project in an intro paragraph instead of an "About" heading.
            return section == "description" && HasIntroParagraph(content);
        }
        catch (RegexMatchTimeoutException)
        {
            return false; // text built to be slow to read does not count as having the section
        }
    }

    private static bool HasIntroParagraph(string content)
    {
        var sectionStart = SubHeadingRegex().Match(content);
        var intro = sectionStart.Success ? content[..sectionStart.Index] : content;

        return intro.Split('\n')
            .Select(l => l.Trim())
            .Any(l => l.Length >= MinIntroLength && l[0] is not ('#' or '!' or '[' or '<'));
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(.+?)\s*#*\s*$", RegexOptions.Multiline, RegexTimeoutMilliseconds)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^\s{0,3}#{2,6}\s", RegexOptions.Multiline, RegexTimeoutMilliseconds)]
    private static partial Regex SubHeadingRegex();
}

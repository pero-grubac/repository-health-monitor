using RepoHealthMonitor.Api.Checkers;

namespace RepoHealthMonitor.Api.Fixes;

/// <summary>
/// Writes a README skeleton, or the sections an existing README lacks. It works from the README as it is now and
/// uses the checker's own section detection, so what it adds is exactly what the check is asking for.
/// </summary>
public class ReadmeFixer : IFixer
{
    public IReadOnlyCollection<string> Codes => ["readme.missing", "readme.too_short", "readme.missing_sections"];

    private static readonly string[] SectionOrder = ["description", "installation", "usage", "license"];

    public FixSuggestion Suggest(string code, FixContext context)
    {
        var required = SectionOrder.Where(context.RequiredReadmeSections.Contains).ToList();
        var kind = KindOf(context);

        if (string.IsNullOrWhiteSpace(context.ReadmeContent))
        {
            var skeleton = $"# {context.RepositoryName}\n\n{string.Join("\n", required.Select(s => Section(s, context, kind)))}";
            return new FixSuggestion(true, null, "A README with the sections your rules ask for.",
                [new FixFile("README.md", FixAction.Create, skeleton, "A new README with a title and the required sections. Fill in the placeholders.")],
                null);
        }

        if (context.MultipleReadmes)
        {
            return FixSuggestion.Unavailable(
                "This repository has more than one README (at the top, in .github/ or in docs/), and which one GitHub shows depends on where they are, so nothing is added to a README automatically.");
        }
        if (context.ReadmePath is null)
            return FixSuggestion.Unavailable("The README is not at the top of the repository, so nothing is added to it automatically.");

        if (!IsMarkdown(context.ReadmePath))
            return FixSuggestion.Unavailable($"The README ({context.ReadmePath ?? "of this repository"}) is not a Markdown file, so sections cannot be added to it safely.");

        var missing = ReadmeChecker.MissingSections(context.ReadmeContent, required);
        if (missing.Count == 0)
        {
            return FixSuggestion.Unavailable(
                $"Every required section is already there. The README just needs more detail (at least {context.MinReadmeLength} characters).");
        }

        var added = string.Join("\n", missing.Select(s => Section(s, context, kind))).TrimEnd('\n') + "\n";
        var length = context.ReadmeContent.Trim().Length + added.Length;
        var summary = $"The missing README sections: {string.Join(", ", missing)}.";
        if (length < context.MinReadmeLength)
            summary += $" The README will still be under the {context.MinReadmeLength}-character minimum until you fill them in.";

        return new FixSuggestion(true, null, summary,
            [new FixFile(context.ReadmePath, FixAction.Append, added, "Added to the end of the README. What is there now stays as it is. Fill in the placeholders.")],
            null);
    }

    private static bool IsMarkdown(string path) =>
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    private static ProjectKind KindOf(FixContext context)
    {
        var kind = ProjectDetector.FromFiles(context.Language, context.FilePaths);
        return kind == ProjectKind.Unknown ? ProjectDetector.FromLanguage(context.Language) : kind;
    }

    /// <summary>One section. Every heading contains the word the checker looks for (Description, Installation, Usage, License).</summary>
    private static string Section(string key, FixContext context, ProjectKind kind) => key switch
    {
        "description" => $"## Description\n\n{(string.IsNullOrWhiteSpace(context.Description) ? "_Describe what this project does and who it is for._" : context.Description.Trim())}\n",
        "installation" => $"## Installation\n\n```bash\ngit clone {context.HtmlUrl}.git\ncd {context.RepositoryName}{Line(Commands(kind).Install)}\n```\n",
        "usage" => Usage(kind),
        "license" => string.IsNullOrWhiteSpace(context.LicenseSpdxId) || context.LicenseSpdxId == "NOASSERTION"
            ? "## License\n\n_State the license this project is released under._\n"
            : $"## License\n\nThis project is licensed under the {context.LicenseSpdxId} license. See the [LICENSE](LICENSE) file for details.\n",
        _ => "",
    };

    private static string Usage(ProjectKind kind)
    {
        var run = Commands(kind).Run;
        return run is null
            ? "## Usage\n\n_Show how to run the project and what it can do._\n"
            : $"## Usage\n\n_Show how to run the project and what it can do._\n\n```bash\n{run}\n```\n";
    }

    private static string Line(string? command) => command is null ? "" : $"\n{command}";

    private static (string? Install, string? Run) Commands(ProjectKind kind) => kind switch
    {
        ProjectKind.DotNet => ("dotnet restore", "dotnet run"),
        ProjectKind.Node => ("npm install", "npm start"),
        ProjectKind.Python => ("pip install -r requirements.txt", null),
        ProjectKind.JavaMaven => ("mvn install", null),
        ProjectKind.JavaGradle => ("./gradlew build", null),
        ProjectKind.Go => ("go build ./...", "go run ."),
        ProjectKind.Rust => ("cargo build", "cargo run"),
        ProjectKind.Flutter => ("flutter pub get", "flutter run"),
        ProjectKind.Dart => ("dart pub get", "dart run"),
        ProjectKind.Php => ("composer install", null),
        ProjectKind.Ruby => ("bundle install", null),
        _ => (null, null),
    };
}

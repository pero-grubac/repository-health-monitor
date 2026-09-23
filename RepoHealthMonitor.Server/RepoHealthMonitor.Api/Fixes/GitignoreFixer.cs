namespace RepoHealthMonitor.Api.Fixes;

/// <summary>A .gitignore for the project's language, or the patterns a bare one is missing.</summary>
public class GitignoreFixer : IFixer
{
    public IReadOnlyCollection<string> Codes => ["gitignore.missing", "gitignore.minimal"];

    public FixSuggestion Suggest(string code, FixContext context)
    {
        var kind = ProjectDetector.FromFiles(context.Language, context.FilePaths);
        if (kind == ProjectKind.Unknown)
            kind = ProjectDetector.FromLanguage(context.Language);

        var what = kind == ProjectKind.Unknown ? "common" : Describe(kind);

        if (context.GitignoreContent is null && context.FilePaths.Contains(".gitignore", StringComparer.OrdinalIgnoreCase))
            return FixSuggestion.Unavailable("The repository has a .gitignore, but its content could not be read just now, so nothing can be safely added to it.");

        if (context.GitignoreContent is null)
        {
            return new FixSuggestion(true, null, $"A .gitignore with the usual {what} patterns.",
                [new FixFile(".gitignore", FixAction.Create, GitignoreTemplates.Render(kind), "A new .gitignore. Build output, dependencies, secrets and editor files stay out of Git.")],
                null);
        }

        var missing = GitignoreTemplates.Render(kind, context.GitignoreContent);
        if (missing.Length == 0)
            return FixSuggestion.Unavailable("The .gitignore already contains every pattern this app would suggest.");

        return new FixSuggestion(true, null, $"The usual {what} patterns your .gitignore does not have yet.",
            [new FixFile(".gitignore", FixAction.Append, missing, "Added to the end of your .gitignore. Your existing patterns stay as they are.")],
            null);
    }

    private static string Describe(ProjectKind kind) => kind switch
    {
        ProjectKind.DotNet => ".NET",
        ProjectKind.Node => "Node.js",
        ProjectKind.JavaMaven => "Java (Maven)",
        ProjectKind.JavaGradle => "Java (Gradle)",
        ProjectKind.Cpp => "C/C++",
        ProjectKind.Php => "PHP",
        _ => kind.ToString(),
    };
}

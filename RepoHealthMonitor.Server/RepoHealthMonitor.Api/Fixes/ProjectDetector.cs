namespace RepoHealthMonitor.Api.Fixes;

public enum ProjectKind
{
    Unknown,
    DotNet,
    Node,
    Python,
    JavaMaven,
    JavaGradle,
    Go,
    Rust,
    Flutter,
    Dart,
    Php,
    Ruby,
    Cpp,
}

/// <summary>Works out what kind of project a repository is, from its files and GitHub's guess at its main language.</summary>
public static class ProjectDetector
{
    /// <summary>The order used when a repository has build files for several kinds and the language does not settle it.</summary>
    private static readonly ProjectKind[] Priority =
    [
        ProjectKind.DotNet, ProjectKind.JavaMaven, ProjectKind.JavaGradle, ProjectKind.Node, ProjectKind.Flutter,
        ProjectKind.Dart, ProjectKind.Python, ProjectKind.Go, ProjectKind.Rust, ProjectKind.Php, ProjectKind.Ruby,
    ];

    /// <summary>
    /// The kind evidenced by build files. Where there are several (a Spring Boot API with a React front end), the
    /// repository's main language decides, then a fixed order. Unknown when no build file is recognised.
    /// </summary>
    public static ProjectKind FromFiles(string? language, IReadOnlyList<string> filePaths)
    {
        var found = Priority.Where(kind => HasBuildFile(kind, filePaths)).ToList();
        if (found.Count == 0)
            return ProjectKind.Unknown;

        var fromLanguage = FromLanguage(language);
        if (found.Contains(fromLanguage))
            return fromLanguage;

        // Java shows up as either build tool, and Dart as either flavour: a language match on the family is enough.
        if (language is "Java" or "Kotlin" && found.Find(k => k is ProjectKind.JavaMaven or ProjectKind.JavaGradle) is var java and not ProjectKind.Unknown)
            return java;
        if (language is "Dart" && found.Find(k => k is ProjectKind.Flutter or ProjectKind.Dart) is var dart and not ProjectKind.Unknown)
            return dart;

        return found[0];
    }

    /// <summary>A guess from GitHub's language alone. Enough for a .gitignore, not for a build.</summary>
    public static ProjectKind FromLanguage(string? language) => language switch
    {
        "C#" or "F#" or "Visual Basic .NET" => ProjectKind.DotNet,
        "JavaScript" or "TypeScript" or "Vue" or "Svelte" or "CSS" or "SCSS" or "HTML" => ProjectKind.Node,
        "Python" or "Jupyter Notebook" => ProjectKind.Python,
        "Java" or "Kotlin" => ProjectKind.JavaMaven,
        "Go" => ProjectKind.Go,
        "Rust" => ProjectKind.Rust,
        "Dart" => ProjectKind.Flutter,
        "PHP" => ProjectKind.Php,
        "Ruby" => ProjectKind.Ruby,
        "C" or "C++" => ProjectKind.Cpp,
        _ => ProjectKind.Unknown,
    };

    private static bool HasBuildFile(ProjectKind kind, IReadOnlyList<string> paths) => kind switch
    {
        ProjectKind.DotNet => paths.Any(p => Ends(p, ".sln") || Ends(p, ".slnx") || Ends(p, ".csproj") || Ends(p, ".fsproj")),
        ProjectKind.JavaMaven => paths.Any(p => Name(p) == "pom.xml"),
        ProjectKind.JavaGradle => paths.Any(p => Name(p) is "build.gradle" or "build.gradle.kts") && !paths.Any(p => Name(p) == "pubspec.yaml"),
        ProjectKind.Node => paths.Any(p => Name(p) == "package.json"),
        ProjectKind.Flutter => paths.Any(p => Name(p) == "pubspec.yaml") && IsFlutter(paths),
        ProjectKind.Dart => paths.Any(p => Name(p) == "pubspec.yaml") && !IsFlutter(paths),
        ProjectKind.Python => paths.Any(p => Name(p) is "requirements.txt" or "pyproject.toml" or "setup.py" or "Pipfile"),
        ProjectKind.Go => paths.Any(p => Name(p) == "go.mod"),
        ProjectKind.Rust => paths.Any(p => Name(p) == "Cargo.toml"),
        ProjectKind.Php => paths.Any(p => Name(p) == "composer.json"),
        ProjectKind.Ruby => paths.Any(p => Name(p) == "Gemfile"),
        _ => false,
    };

    /// <summary>A pubspec next to platform folders or a Flutter entry point is a Flutter app rather than plain Dart.</summary>
    private static bool IsFlutter(IReadOnlyList<string> paths) =>
        paths.Any(p => p.StartsWith("android/", StringComparison.Ordinal) || p.StartsWith("ios/", StringComparison.Ordinal)
            || p.EndsWith("lib/main.dart", StringComparison.Ordinal));

    /// <summary>The file name of a path, e.g. <c>pom.xml</c> for <c>api/pom.xml</c>.</summary>
    internal static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];

    private static bool Ends(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the file is at the top level of the repository.</summary>
    internal static bool IsAtRoot(string path) => !path.Contains('/');
}

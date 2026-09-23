namespace RepoHealthMonitor.Api.Fixes;

/// <summary>Ready-made .gitignore patterns per kind of project, in named groups so an existing file can be topped up.</summary>
public static class GitignoreTemplates
{
    public record Group(string Header, string[] Patterns);

    /// <summary>What every project should ignore, whatever it is written in.</summary>
    private static readonly Group[] Common =
    [
        new("Environment and secrets", [".env", ".env.local", ".env.*.local"]),
        new("Operating system files", [".DS_Store", "Thumbs.db", "desktop.ini"]),
        new("Editors and IDEs", [".idea/", ".vscode/", "*.swp", "*.suo", "*.user"]),
        new("Logs", ["*.log", "logs/"]),
    ];

    private static readonly Dictionary<ProjectKind, Group[]> ByKind = new()
    {
        [ProjectKind.DotNet] =
        [
            new("Build output", ["bin/", "obj/", "[Dd]ebug/", "[Rr]elease/", "artifacts/"]),
            new("Visual Studio", [".vs/", "*.rsuser", "*.userprefs", "TestResults/"]),
            new("NuGet", ["*.nupkg", "packages/"]),
        ],
        [ProjectKind.Node] =
        [
            new("Dependencies", ["node_modules/"]),
            new("Build output", ["dist/", "build/", ".next/", ".svelte-kit/", ".nuxt/", ".output/", "coverage/"]),
            new("Package manager logs", ["npm-debug.log*", "yarn-debug.log*", "yarn-error.log*", "pnpm-debug.log*"]),
            new("Caches", [".cache/", ".parcel-cache/", ".eslintcache"]),
        ],
        [ProjectKind.Python] =
        [
            new("Byte-compiled files", ["__pycache__/", "*.py[cod]", "*$py.class"]),
            new("Virtual environments", [".venv/", "venv/", "env/", "ENV/"]),
            new("Packaging and tests", ["build/", "dist/", "*.egg-info/", ".pytest_cache/", ".mypy_cache/", ".coverage", "htmlcov/"]),
            new("Notebooks", [".ipynb_checkpoints/"]),
        ],
        [ProjectKind.JavaMaven] =
        [
            new("Build output", ["target/", "*.class", "*.jar", "*.war", "*.ear"]),
            new("IntelliJ and Eclipse", ["*.iml", ".classpath", ".project", ".settings/"]),
        ],
        [ProjectKind.JavaGradle] =
        [
            new("Build output", ["build/", ".gradle/", "*.class", "*.jar", "*.war", "out/"]),
            new("IntelliJ and Eclipse", ["*.iml", ".classpath", ".project", ".settings/"]),
            new("Local configuration", ["local.properties"]),
        ],
        [ProjectKind.Go] =
        [
            new("Binaries and build output", ["*.exe", "*.exe~", "*.dll", "*.so", "*.dylib", "bin/"]),
            new("Tests and tooling", ["*.test", "*.out", "vendor/"]),
        ],
        [ProjectKind.Rust] =
        [
            new("Build output", ["target/", "**/*.rs.bk"]),
            new("Debug information", ["*.pdb"]),
        ],
        [ProjectKind.Flutter] =
        [
            new("Dart and Flutter tooling", [".dart_tool/", ".packages", ".pub-cache/", ".pub/", "build/", ".flutter-plugins", ".flutter-plugins-dependencies"]),
            new("Generated and local files", ["*.g.dart", "*.freezed.dart", "local.properties", "**/ios/Pods/", "**/android/.gradle/", "**/android/key.properties", "*.jks"]),
        ],
        [ProjectKind.Dart] =
        [
            new("Dart tooling", [".dart_tool/", ".packages", ".pub-cache/", ".pub/", "build/", "pubspec.lock"]),
        ],
        [ProjectKind.Php] =
        [
            new("Dependencies", ["vendor/", "composer.phar"]),
            new("Caches and local files", [".phpunit.result.cache", "storage/*.key", "*.cache"]),
        ],
        [ProjectKind.Ruby] =
        [
            new("Dependencies and builds", [".bundle/", "vendor/bundle/", "*.gem", "pkg/"]),
            new("Caches and coverage", [".yardoc/", "coverage/", "tmp/", "log/"]),
        ],
        [ProjectKind.Cpp] =
        [
            new("Build output", ["build/", "cmake-build-*/", "out/", "*.o", "*.obj", "*.a", "*.lib", "*.so", "*.dll", "*.exe"]),
            new("CMake", ["CMakeCache.txt", "CMakeFiles/", "cmake_install.cmake"]),
        ],
    };

    /// <summary>The groups for a kind of project, followed by the ones every project needs.</summary>
    public static IReadOnlyList<Group> For(ProjectKind kind) =>
        [.. ByKind.GetValueOrDefault(kind) ?? [], .. Common];

    /// <summary>
    /// The template as file text. With <paramref name="existing"/> given, only the patterns it does not already
    /// contain are written (and a group with nothing new is left out), so the result can be added to the file's end.
    /// </summary>
    public static string Render(ProjectKind kind, string? existing = null)
    {
        var have = existing is null
            ? []
            : existing.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToHashSet();

        var blocks = new List<string>();
        foreach (var group in For(kind))
        {
            var wanted = group.Patterns.Where(p => !have.Contains(p)).ToList();
            if (wanted.Count == 0)
                continue;

            have.UnionWith(wanted); // a pattern listed in two groups is written once
            blocks.Add($"# {group.Header}\n{string.Join('\n', wanted)}");
        }

        return blocks.Count == 0 ? "" : string.Join("\n\n", blocks) + "\n";
    }
}

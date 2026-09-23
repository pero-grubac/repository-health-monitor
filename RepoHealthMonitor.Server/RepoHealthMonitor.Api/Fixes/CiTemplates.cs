namespace RepoHealthMonitor.Api.Fixes;

/// <summary>
/// GitHub Actions workflows that build (and test, where the project has tests) on every push and pull request. They are written
/// to be safe to run: read-only token, a time limit, no secrets, no <c>pull_request_target</c>, and no third-party action except
/// where the project cannot be built without one (Flutter), which is pinned to an exact commit.
/// </summary>
public static class CiTemplates
{
    public const string WorkflowPath = ".github/workflows/ci.yml";

    /// <summary>The Flutter action, pinned to the commit of tag v2 so it cannot change under the workflow.</summary>
    private const string FlutterAction = "subosito/flutter-action@1a449444c387b1966244ae4d4f8c696479add0b2 # v2";

    /// <summary>Kinds this app can write a workflow for. Others (PHP, Ruby, C++) are left to the developer.</summary>
    public static bool Supports(ProjectKind kind) =>
        kind is ProjectKind.DotNet or ProjectKind.Node or ProjectKind.Python or ProjectKind.JavaMaven
            or ProjectKind.JavaGradle or ProjectKind.Go or ProjectKind.Rust or ProjectKind.Flutter or ProjectKind.Dart;

    /// <summary>
    /// Whether a name that comes from the repository (its default branch, a solution file) is safe to write into a workflow, where
    /// it ends up inside YAML and a shell command. Git allows quotes, dollar signs and even line breaks in file names; none of
    /// those may reach a workflow, so anything unusual is refused rather than escaped.
    /// </summary>
    public static bool IsSafeName(string name) =>
        name.Length is > 0 and <= 200 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/' or ' ' or '+' or '@' or '~' or ',')
        && !name.Contains("..") && !name.StartsWith('-') && !name.StartsWith(' ') && !name.EndsWith(' ');

    /// <summary>The solution (or, failing that, the project) the .NET workflow builds: the shallowest one, wherever it is.</summary>
    public static string? DotNetTarget(IReadOnlyList<string> paths) =>
        paths
            .Where(p => p.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Count(c => c == '/')).ThenBy(p => p, StringComparer.Ordinal).FirstOrDefault()
        ?? paths.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Count(c => c == '/')).ThenBy(p => p, StringComparer.Ordinal).FirstOrDefault();

    /// <param name="kind">A kind for which <see cref="Supports"/> is true.</param>
    /// <param name="branch">The repository's default branch, which the workflow watches. Must satisfy <see cref="IsSafeName"/>.</param>
    /// <param name="filePaths">The repository's files, used to pick the right commands (a lock file, a Gradle wrapper, the solution file).</param>
    public static string Workflow(ProjectKind kind, string branch, IReadOnlyList<string> filePaths)
    {
        if (!IsSafeName(branch))
            throw new ArgumentException("The branch name has characters that must not be written into a workflow.", nameof(branch));

        var steps = kind switch
        {
            ProjectKind.DotNet => DotNet(filePaths),
            ProjectKind.Node => Node(filePaths),
            ProjectKind.Python => Python(filePaths),
            ProjectKind.JavaMaven => Steps(
                Step("Set up Java", "uses: actions/setup-java@v4\n        with:\n          distribution: temurin\n          java-version: \"17\"\n          cache: maven"),
                Step("Build and test", "run: mvn --batch-mode verify")),
            ProjectKind.JavaGradle => JavaGradle(filePaths),
            ProjectKind.Go => Steps(
                Step("Set up Go", "uses: actions/setup-go@v5\n        with:\n          go-version: stable"),
                Step("Build", "run: go build ./..."),
                Step("Test", "run: go test ./...")),
            // Rust and Gradle are already installed on GitHub's runners, so no third-party action is needed for them.
            ProjectKind.Rust => Steps(
                Step("Build", "run: cargo build --verbose"),
                Step("Test", "run: cargo test --verbose")),
            ProjectKind.Flutter => Steps(
                Step("Set up Flutter", $"uses: {FlutterAction}\n        with:\n          channel: stable\n          cache: true"),
                Step("Get packages", "run: flutter pub get"),
                Step("Analyze", "run: flutter analyze"),
                Step("Test", "run: flutter test")),
            ProjectKind.Dart => Steps(
                Step("Set up Dart", "uses: dart-lang/setup-dart@v1"),
                Step("Get packages", "run: dart pub get"),
                Step("Analyze", "run: dart analyze"),
                Step("Test", "run: dart test")),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No workflow for this kind of project."),
        };

        return $"""
            name: CI

            on:
              push:
                branches: ["{branch}"]
              pull_request:
                branches: ["{branch}"]

            permissions:
              contents: read

            jobs:
              build:
                runs-on: ubuntu-latest
                timeout-minutes: 15
                steps:
                  - name: Check out the code
                    uses: actions/checkout@v4
                    with:
                      persist-credentials: false
            {steps}
            """.Replace("\r\n", "\n") + "\n";
    }

    private static string DotNet(IReadOnlyList<string> paths)
    {
        var target = DotNetTarget(paths);
        if (target is not null && !IsSafeName(target))
            throw new ArgumentException("The solution file name has characters that must not be written into a workflow.", nameof(paths));

        var arg = target is null ? "" : $" \"{target}\"";

        return Steps(
            Step("Set up .NET", "uses: actions/setup-dotnet@v4\n        with:\n          dotnet-version: 8.0.x"),
            Step("Restore", $"run: dotnet restore{arg}"),
            Step("Build", $"run: dotnet build{arg} --no-restore --configuration Release"),
            Step("Test", $"run: dotnet test{arg} --no-build --configuration Release --verbosity normal"));
    }

    private static string Node(IReadOnlyList<string> paths)
    {
        var hasLock = paths.Contains("package-lock.json");
        return Steps(
            Step("Set up Node.js", $"uses: actions/setup-node@v4\n        with:\n          node-version: lts/*{(hasLock ? "\n          cache: npm" : "")}"),
            Step("Install dependencies", hasLock ? "run: npm ci" : "run: npm install"),
            Step("Build", "run: npm run build --if-present"),
            Step("Test", "run: npm test --if-present"));
    }

    private static string Python(IReadOnlyList<string> paths)
    {
        var hasRequirements = paths.Contains("requirements.txt");
        var hasPyproject = paths.Contains("pyproject.toml");
        var install = hasRequirements
            ? "run: python -m pip install --upgrade pip && pip install -r requirements.txt"
            : hasPyproject ? "run: python -m pip install --upgrade pip && pip install ." : "run: python -m pip install --upgrade pip";

        return Steps(
            Step("Set up Python", "uses: actions/setup-python@v5\n        with:\n          python-version: \"3.x\""),
            Step("Install dependencies", install),
            Step("Test", "run: python -m pip install pytest && pytest"));
    }

    private static string JavaGradle(IReadOnlyList<string> paths)
    {
        var wrapper = paths.Contains("gradlew");
        return Steps(
            Step("Set up Java", "uses: actions/setup-java@v4\n        with:\n          distribution: temurin\n          java-version: \"17\""),
            wrapper ? Step("Make the wrapper executable", "run: chmod +x gradlew") : Step("Show the Gradle version", "run: gradle --version"),
            Step("Build and test", wrapper ? "run: ./gradlew build" : "run: gradle build"));
    }

    private static (string Name, string Body) Step(string name, string body) => (name, body);

    /// <summary>Renders the steps as YAML list items, indented to sit under <c>steps:</c>.</summary>
    private static string Steps(params (string Name, string Body)[] steps) =>
        string.Join("\n", steps.Select(s => $"      - name: {s.Name}\n        {s.Body}"));
}

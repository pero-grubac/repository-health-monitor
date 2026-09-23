using System.Text.RegularExpressions;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

public partial class TestsChecker : IChecker
{
    /// <summary>Folders holding third-party or generated code, never counted as tests.</summary>
    private static readonly HashSet<string> IgnoredFolders =
        new(["node_modules", "vendor", "bin", "obj", "dist", "build", "target"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> TestFolders =
        new(["test", "tests", "__tests__", "spec", "specs", "e2e"], StringComparer.OrdinalIgnoreCase);

    public string Key => "tests";
    public string Name => "Tests";
    public CheckDefaults Defaults => new(20, Severity.Warning);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules)
    {
        var paths = repo.FilePaths
            .Where(p => !p.Split('/').Any(IgnoredFolders.Contains))
            .ToList();

        if (paths.Any(IsTestFile))
            return new CheckOutcome(1, "tests.ok", "Tests found");

        if (paths.Any(p => ConfigRegex().IsMatch(p)))
            return new CheckOutcome(0.5, "tests.config_only", "A test framework is configured but no tests were found");

        return new CheckOutcome(0, "tests.missing", "No tests found");
    }

    private static bool IsTestFile(string path)
    {
        if (TestFileRegex().IsMatch(path)) return true;

        // Any file inside a test folder, e.g. "MyApp.Tests/Helpers/Fixture.cs" or "tests/data.json".
        var folders = path.Split('/')[..^1];
        return folders.Any(f => TestFolders.Contains(f) || f.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
                                                     || f.EndsWith(".Test", StringComparison.OrdinalIgnoreCase));
    }

    // foo.test.ts, foo.spec.js, foo_test.go, test_foo.py, FooTests.cs, FooTest.java
    [GeneratedRegex(@"(\.(test|spec)\.[^/]+$)|(_test\.[^/]+$)|((^|/)test_[^/]+\.py$)|(Tests?\.(cs|java|kt)$)")]
    private static partial Regex TestFileRegex();

    [GeneratedRegex(
        @"(^|/)(jest\.config\.[^/]+|vitest\.config\.[^/]+|pytest\.ini|conftest\.py|phpunit\.xml(\.dist)?|karma\.conf\.[^/]+|\.mocharc\.[^/]+|playwright\.config\.[^/]+|cypress\.config\.[^/]+)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex ConfigRegex();
}

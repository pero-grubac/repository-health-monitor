using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Fixes;

/// <summary>A GitHub Actions workflow that builds the project, when its build files make the right commands certain.</summary>
public class CiFixer : IFixer
{
    public IReadOnlyCollection<string> Codes => ["cicd.missing"];

    public FixSuggestion Suggest(string code, FixContext context)
    {
        // The scan may be days old: if CI has been set up since (with any provider), there is nothing to add.
        var current = new CiCdChecker().Check(new RepositoryData { Name = context.RepositoryName, FilePaths = context.FilePaths }, new RuleConfig());
        if (current.Code == "cicd.ok")
            return FixSuggestion.Unavailable($"{current.Message} now, so there is nothing to add.");

        // Only build files count as evidence: guessing commands from a language name would write a workflow that fails.
        var kind = ProjectDetector.FromFiles(context.Language, context.FilePaths);

        if (kind == ProjectKind.Unknown)
            return FixSuggestion.Unavailable("No build file was found (such as package.json, pom.xml, a .sln or go.mod), so the right commands cannot be known.");
        if (!CiTemplates.Supports(kind))
            return FixSuggestion.Unavailable($"There is no workflow template for {kind} projects yet.");
        if (!RootHasBuildFile(kind, context.FilePaths))
            return FixSuggestion.Unavailable("The project files are in a subfolder, and a workflow for that needs paths only you can choose.");

        // A branch or file name is written into the workflow, so one with unusual characters is refused instead of escaped.
        if (!CiTemplates.IsSafeName(context.DefaultBranch))
            return FixSuggestion.Unavailable("The default branch name has unusual characters, so it is not written into a workflow automatically.");
        if (kind == ProjectKind.DotNet && CiTemplates.DotNetTarget(context.FilePaths) is { } target && !CiTemplates.IsSafeName(target))
            return FixSuggestion.Unavailable("The solution file name has unusual characters, so it is not written into a workflow automatically.");

        return new FixSuggestion(true, null, $"A GitHub Actions workflow that builds and tests on every push and pull request to {context.DefaultBranch}.",
            [new FixFile(CiTemplates.WorkflowPath, FixAction.Create, CiTemplates.Workflow(kind, context.DefaultBranch, context.FilePaths),
                "A new workflow. Check the tool versions match what your project uses. Add it yourself on GitHub: the app never writes files under .github/, because workflows run with your repository's secrets.")],
            null);
    }

    /// <summary>
    /// The workflow runs at the repository root, so the project's build file has to be there. .NET is the exception:
    /// its workflow names the solution or project file by path, wherever it is.
    /// </summary>
    private static bool RootHasBuildFile(ProjectKind kind, IReadOnlyList<string> paths) => kind switch
    {
        ProjectKind.DotNet => true,
        ProjectKind.Node => paths.Contains("package.json"),
        ProjectKind.JavaMaven => paths.Contains("pom.xml"),
        ProjectKind.JavaGradle => paths.Contains("build.gradle") || paths.Contains("build.gradle.kts"),
        ProjectKind.Python => paths.Any(p => p is "requirements.txt" or "pyproject.toml" or "setup.py" or "Pipfile"),
        ProjectKind.Go => paths.Contains("go.mod"),
        ProjectKind.Rust => paths.Contains("Cargo.toml"),
        ProjectKind.Flutter or ProjectKind.Dart => paths.Contains("pubspec.yaml"),
        _ => false,
    };
}

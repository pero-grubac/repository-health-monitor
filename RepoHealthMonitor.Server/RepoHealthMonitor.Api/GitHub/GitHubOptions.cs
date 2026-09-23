namespace RepoHealthMonitor.Api.GitHub;

public class GitHubOptions
{
    public const string Section = "GitHub";

    /// <summary>Whose repositories are monitored.</summary>
    public string Username { get; set; } = "";

    /// <summary>
    /// Optional read-only token. Without it GitHub allows 60 requests/hour, with it 5000.
    /// Set it with <c>dotnet user-secrets</c> locally or the <c>GitHub__Token</c> environment variable when deployed.
    /// </summary>
    public string? Token { get; set; }

    /// <summary>
    /// Also monitor the user's private repositories. Needs a <see cref="Token"/> that can read them (a fine-grained
    /// token with read-only Metadata and Contents access). Private repositories are visible to the admin only.
    /// </summary>
    public bool IncludePrivate { get; set; }

    /// <summary>
    /// Lets the admin create real GitHub issues from the app's issues. Leave it empty and the feature is off.
    /// It is deliberately a different token from <see cref="Token"/>: a fine-grained token with only Issues
    /// read &amp; write on the repositories you choose, so the scanner itself can never write to GitHub.
    /// Set it with <c>dotnet user-secrets</c> locally or <c>GitHub__IssuesToken</c> when deployed.
    /// </summary>
    public string? IssuesToken { get; set; }

    /// <summary>
    /// Lets the admin open a DRAFT pull request that carries a suggested fix. Leave it empty and the feature is off.
    /// It is a third token, separate from both others: a fine-grained token with Contents and Pull requests
    /// read &amp; write on the repositories you choose. The app only ever creates a new <c>repohealth/</c> branch and
    /// a draft pull request with it; it has no code that merges or changes an existing branch.
    /// Set it with <c>dotnet user-secrets</c> locally or <c>GitHub__FixesToken</c> when deployed.
    /// </summary>
    public string? FixesToken { get; set; }
}

using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>Stands in for GitHub's OAuth endpoints: scriptable answers, and a record of what the app asked.</summary>
public sealed class FakeGitHubOAuthClient : IGitHubOAuthClient
{
    public const string AccessToken = "gho_fake_secret_access_token";

    /// <summary>What the code exchange returns. Null means GitHub refused.</summary>
    public string? Token { get; set; } = AccessToken;

    /// <summary>Who the token belongs to. Null means the lookup failed.</summary>
    public GitHubUser? User { get; set; } = new(ApiFactory.AdminGitHubId, "pero-grubac");

    public List<(string Code, string Verifier)> Exchanges { get; } = [];
    public List<string> UserLookups { get; } = [];

    public Task<string?> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken ct = default)
    {
        Exchanges.Add((code, codeVerifier));
        return Task.FromResult(Token);
    }

    public Task<GitHubUser?> GetUserAsync(string accessToken, CancellationToken ct = default)
    {
        UserLookups.Add(accessToken);
        return Task.FromResult(User);
    }
}

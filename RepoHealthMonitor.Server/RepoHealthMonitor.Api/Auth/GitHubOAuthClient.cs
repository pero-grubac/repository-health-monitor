using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace RepoHealthMonitor.Api.Auth;

public record GitHubUser(long Id, string Login);

/// <summary>The two calls of the OAuth code flow. An interface so the login flow can be tested without GitHub.</summary>
public interface IGitHubOAuthClient
{
    /// <summary>Trades the one-time code for an access token, or null when GitHub refuses.</summary>
    Task<string?> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken ct = default);

    /// <summary>Who the access token belongs to, or null on any failure.</summary>
    Task<GitHubUser?> GetUserAsync(string accessToken, CancellationToken ct = default);
}

public class GitHubOAuthClient(HttpClient http, IOptions<AuthOptions> options, ILogger<GitHubOAuthClient> log)
    : IGitHubOAuthClient
{
    public const string AuthorizeUrl = "https://github.com/login/oauth/authorize";
    private const string TokenUrl = "https://github.com/login/oauth/access_token";
    private const string UserUrl = "https://api.github.com/user";

    public async Task<string?> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken ct = default)
    {
        var github = options.Value.GitHub;
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = github.ClientId,
                ["client_secret"] = github.ClientSecret,
                ["code"] = code,
                ["code_verifier"] = codeVerifier,
            }),
        };
        // Without this GitHub answers in form encoding instead of JSON.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("GitHub token exchange failed with HTTP {Status}", (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
            if (body?.AccessToken is null)
            {
                // GitHub reports a bad or reused code as HTTP 200 with an "error" field.
                log.LogWarning("GitHub refused the code: {Error}", body?.Error ?? "no access token returned");
                return null;
            }
            return body.AccessToken;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning(ex, "GitHub token exchange could not be completed");
            return null;
        }
    }

    public async Task<GitHubUser?> GetUserAsync(string accessToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UserUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("GitHub user lookup failed with HTTP {Status}", (int)response.StatusCode);
                return null;
            }

            var user = await response.Content.ReadFromJsonAsync<UserResponse>(ct);
            return user is { Id: > 0, Login.Length: > 0 } ? new GitHubUser(user.Id, user.Login) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning(ex, "GitHub user lookup could not be completed");
            return null;
        }
    }

    private record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("error")] string? Error);

    private record UserResponse(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("login")] string? Login);
}

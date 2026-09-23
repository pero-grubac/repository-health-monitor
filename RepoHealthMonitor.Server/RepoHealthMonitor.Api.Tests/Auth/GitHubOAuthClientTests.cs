using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Tests.Auth;

/// <summary>The real client, against a scripted HTTP layer: what it sends, and how it copes with GitHub's answers.</summary>
public class GitHubOAuthClientTests
{
    private sealed record Captured(HttpMethod Method, string Url, Dictionary<string, string> Headers, string Body);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(new Captured(
                request.Method,
                request.RequestUri!.ToString(),
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    private static (GitHubOAuthClient Client, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        var options = Options.Create(new AuthOptions
        {
            GitHub = { ClientId = "my-client-id", ClientSecret = "my-client-secret", AllowedUserId = 1 },
        });
        return (new GitHubOAuthClient(new HttpClient(handler), options, NullLogger<GitHubOAuthClient>.Instance), handler);
    }

    // ---- exchanging the code -----------------------------------------------------------------------

    [Fact]
    public async Task Exchange_PostsTheRightFormToGitHubAndAsksForJson()
    {
        var (client, handler) = Create(_ => Json("""{"access_token":"gho_abc","token_type":"bearer","scope":""}"""));

        var token = await client.ExchangeCodeAsync("the-code", "the-verifier");

        Assert.Equal("gho_abc", token);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://github.com/login/oauth/access_token", request.Url);
        Assert.Contains("application/json", request.Headers["Accept"]);
        var form = System.Web.HttpUtility.ParseQueryString(request.Body);
        Assert.Equal("my-client-id", form["client_id"]);
        Assert.Equal("my-client-secret", form["client_secret"]);
        Assert.Equal("the-code", form["code"]);
        Assert.Equal("the-verifier", form["code_verifier"]);
    }

    [Fact]
    public async Task Exchange_TreatsGitHubsHttp200WithAnErrorFieldAsAFailure()
    {
        // This is how GitHub reports a bad, expired or already used code.
        var (client, _) = Create(_ => Json("""{"error":"bad_verification_code","error_description":"The code passed is incorrect or expired."}"""));

        Assert.Null(await client.ExchangeCodeAsync("used-code", "v"));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Exchange_ReturnsNullOnHttpErrors(HttpStatusCode status)
    {
        var (client, _) = Create(_ => Json("{}", status));

        Assert.Null(await client.ExchangeCodeAsync("c", "v"));
    }

    [Fact]
    public async Task Exchange_ReturnsNullWhenGitHubIsUnreachable()
    {
        var (client, _) = Create(_ => throw new HttpRequestException("connection refused"));

        Assert.Null(await client.ExchangeCodeAsync("c", "v"));
    }

    [Fact]
    public async Task Exchange_ReturnsNullForAnAnswerThatIsNotJson()
    {
        var (client, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>oops</html>") });

        Assert.Null(await client.ExchangeCodeAsync("c", "v"));
    }

    // ---- asking who the token belongs to -----------------------------------------------------------

    [Fact]
    public async Task User_IsRequestedWithTheBearerTokenAndReadFromTheAnswer()
    {
        var (client, handler) = Create(_ => Json("""{"id":93200501,"login":"pero-grubac","type":"User"}"""));

        var user = await client.GetUserAsync("gho_abc");

        Assert.Equal(new GitHubUser(93200501, "pero-grubac"), user);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/user", request.Url);
        Assert.Equal("Bearer gho_abc", request.Headers["Authorization"]);
        Assert.Contains("application/vnd.github+json", request.Headers["Accept"]);
        Assert.Equal("2022-11-28", request.Headers["X-GitHub-Api-Version"]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task User_ReturnsNullOnHttpErrors(HttpStatusCode status)
    {
        var (client, _) = Create(_ => Json("""{"message":"Bad credentials"}""", status));

        Assert.Null(await client.GetUserAsync("bad"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"id":0,"login":"x"}""")]
    [InlineData("""{"id":5}""")]
    [InlineData("""{"id":5,"login":""}""")]
    [InlineData("not json")]
    public async Task User_ReturnsNullWhenTheAnswerLacksAnIdOrLogin(string body)
    {
        var (client, _) = Create(_ => Json(body));

        Assert.Null(await client.GetUserAsync("t"));
    }

    [Fact]
    public async Task User_ReturnsNullWhenGitHubIsUnreachable()
    {
        var (client, _) = Create(_ => throw new HttpRequestException("timeout"));

        Assert.Null(await client.GetUserAsync("t"));
    }
}

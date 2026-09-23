using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>Shared setup for tests of the admin API: a test host, sessions for each audience, and request helpers.</summary>
public abstract class AdminApiTestBase : IDisposable
{
    protected readonly ApiFactory Factory = new();
    protected readonly HttpClient Client;
    private static int _nextGitHubId = 9000;

    protected AdminApiTestBase() => Client = Factory.CreateClient();

    public void Dispose()
    {
        Client.Dispose();
        Factory.Dispose();
        GC.SuppressFinalize(this);
    }

    protected DateTimeOffset Now => Factory.Clock.Now;
    private TokenService Tokens => Factory.Services.GetRequiredService<TokenService>();
    protected string Admin => Tokens.IssueAdmin(ApiFactory.AdminGitHubId, "admin").Token;

    protected async Task<string> Friend()
    {
        var passcode = new Passcode { Label = "Anna", CodeHash = Guid.NewGuid().ToString("N"), ExpiresAt = Now.AddHours(6) };
        await Factory.SeedAsync(async db => await db.Passcodes.AddAsync(passcode));
        return Tokens.IssueFriend(passcode.Id, "Anna", passcode.ExpiresAt).Token;
    }

    protected Task<HttpResponseMessage> Send(HttpMethod method, string url, string? session = null, object? json = null, bool csrf = true)
    {
        var request = new HttpRequestMessage(method, url);
        if (session is not null) request.Headers.Add("Cookie", $"rh_session={session}");
        if (csrf && method != HttpMethod.Get) request.Headers.Add("X-Requested-With", "test");
        if (json is not null) request.Content = JsonContent.Create(json);
        return Client.SendAsync(request);
    }

    protected async Task<JsonElement> GetJson(string url)
    {
        var response = await Send(HttpMethod.Get, url, Admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    protected async Task<HttpResponseMessage> Put(string url, object json) => await Send(HttpMethod.Put, url, Admin, json);

    protected async Task<Repository> Repo(string name, int? score = null, Audience audience = Audience.Hidden, bool tracked = true, bool isPrivate = false)
    {
        var repo = new Repository
        {
            GitHubId = Interlocked.Increment(ref _nextGitHubId),
            Name = name,
            FullName = $"pero-grubac/{name}",
            Description = $"{name} description",
            Language = "C#",
            HtmlUrl = $"https://github.com/pero-grubac/{name}",
            IsTracked = tracked,
            LatestScore = score,
            LastScannedAt = score is null ? null : Now,
            IsPrivate = isPrivate,
        };
        repo.SetAudience(audience);
        await Factory.SeedAsync(async db => await db.Repositories.AddAsync(repo));
        return repo;
    }

    /// <summary>A repository that passes every check. Used to see what a scan makes of a given set of rules.</summary>
    protected RepositoryData GoodData(string name) => new()
    {
        Name = name,
        Description = "A useful project",
        ReadmeContent = "# Demo\n" + new string('x', 250) + "\n## Installation\nx\n## Usage\nx\n",
        LicenseSpdxId = "MIT",
        GitignoreContent = "bin/\nobj/\n.env\n",
        FilePaths = [".gitignore", ".github/workflows/ci.yml", "tests/a.test.ts"],
        LastCommitAt = Now.AddDays(-1),
    };

    /// <summary>Runs a scan through the API and waits for it to finish.</summary>
    protected async Task ScanAndWait()
    {
        var response = await Send(HttpMethod.Post, "/api/admin/scans", Admin);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await Factory.Services.GetRequiredService<ScanCoordinator>().WaitUntilIdleAsync();
    }

    protected static IEnumerable<string> Names(JsonElement array, string property = "name") =>
        array.EnumerateArray().Select(e => e.GetProperty(property).GetString()!);
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

public class FriendReposApiTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;
    private static int _nextGitHubId = 1000;

    public FriendReposApiTests() => _client = _factory.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private TokenService Tokens => _factory.Services.GetRequiredService<TokenService>();

    private async Task<string> FriendSession()
    {
        var passcode = new Passcode
        {
            Label = "Anna",
            CodeHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = _factory.Clock.Now.AddHours(6),
        };
        await _factory.SeedAsync(async db => await db.Passcodes.AddAsync(passcode));
        return Tokens.IssueFriend(passcode.Id, passcode.Label, passcode.ExpiresAt).Token;
    }

    private string AdminSession() => Tokens.IssueAdmin(ApiFactory.AdminGitHubId, "admin").Token;

    private Task<HttpResponseMessage> Get(string url, string? session = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (session is not null) request.Headers.Add("Cookie", $"rh_session={session}");
        return _client.SendAsync(request);
    }

    private async Task<JsonElement> GetJson(string url, string session)
    {
        var response = await Get(url, session);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Repository> Seed(
        string name, int? score, bool isPublic = false, bool friends = false, bool tracked = true)
    {
        var repo = new Repository
        {
            GitHubId = Interlocked.Increment(ref _nextGitHubId),
            Name = name,
            FullName = $"pero-grubac/{name}",
            Description = $"{name} description",
            Language = "C#",
            HtmlUrl = $"https://github.com/pero-grubac/{name}",
            IsPublic = isPublic,
            IsFriendVisible = friends,
            IsTracked = tracked,
            LatestScore = score,
            LastScannedAt = score is null ? null : _factory.Clock.Now,
        };
        await _factory.SeedAsync(async db => await db.Repositories.AddAsync(repo));
        return repo;
    }

    private async Task Scan(Repository repo, DateTimeOffset at, int score, params CheckResult[] checks)
    {
        await _factory.SeedAsync(async db =>
        {
            var run = new ScanRun { Status = ScanStatus.Completed };
            db.ScanRuns.Add(run);
            db.ScanResults.Add(new ScanResult
            {
                ScanRun = run, RepositoryId = repo.Id, HealthScore = score, ScannedAt = at, CheckResults = checks.ToList(),
            });
            await Task.CompletedTask;
        });
    }

    private static CheckResult Check(string key, bool passed, int score, int max, string message,
        Severity severity = Severity.Warning) =>
        new() { CheckerKey = key, Code = $"{key}.code", Passed = passed, Score = score, MaxScore = max, Severity = severity, Message = message };

    private async Task AddIssue(Repository repo, string key, Severity severity, string title,
        DateTimeOffset openedAt, DateTimeOffset? closedAt = null)
    {
        await _factory.SeedAsync(async db => await db.Issues.AddAsync(new Issue
        {
            RepositoryId = repo.Id, CheckerKey = key, Code = $"{key}.{Guid.NewGuid():N}", Severity = severity,
            Title = title, OpenedAt = openedAt, ClosedAt = closedAt, GitHubIssueNumber = 77,
        }));
    }

    private static JsonElement? Find(JsonElement list, string name) =>
        list.GetProperty("repos").EnumerateArray()
            .Where(r => r.GetProperty("name").GetString() == name)
            .Select(r => (JsonElement?)r)
            .FirstOrDefault();

    // ---- who can call it ---------------------------------------------------------------------------

    [Fact]
    public async Task Guests_AreTurnedAway()
    {
        var repo = await Seed("a", 80, isPublic: true);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/friend/repos")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get($"/api/friend/repos/{repo.Id}")).StatusCode);
    }

    [Fact]
    public async Task FriendsAndTheAdmin_AreLetIn()
    {
        var repo = await Seed("a", 80, isPublic: true);

        foreach (var session in new[] { await FriendSession(), AdminSession() })
        {
            Assert.Equal(HttpStatusCode.OK, (await Get("/api/friend/repos", session)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Get($"/api/friend/repos/{repo.Id}", session)).StatusCode);
        }
    }

    [Fact]
    public async Task ARevokedPasscode_LosesAccessImmediately()
    {
        var passcode = new Passcode { Label = "Anna", CodeHash = "h", ExpiresAt = _factory.Clock.Now.AddHours(1) };
        await _factory.SeedAsync(async db => await db.Passcodes.AddAsync(passcode));
        var session = Tokens.IssueFriend(passcode.Id, "Anna", passcode.ExpiresAt).Token;
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/friend/repos", session)).StatusCode);

        await _factory.SeedAsync(async db => (await db.Passcodes.FindAsync(passcode.Id))!.RevokedAt = _factory.Clock.Now);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Get("/api/friend/repos", session)).StatusCode);
    }

    [Fact]
    public async Task Responses_AreNeverCached()
    {
        var response = await Get("/api/friend/repos", await FriendSession());

        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    // ---- what they can see -------------------------------------------------------------------------

    [Fact]
    public async Task Friends_SeePublicAndFriendsOnlyRepos_ButNotHiddenOrUntrackedOnes()
    {
        await Seed("public", 90, isPublic: true);
        await Seed("friends-only", 90, friends: true);
        await Seed("hidden", 90);
        await Seed("untracked", 90, isPublic: true, friends: true, tracked: false);

        var json = await GetJson("/api/friend/repos", await FriendSession());

        Assert.NotNull(Find(json, "public"));
        Assert.NotNull(Find(json, "friends-only"));
        Assert.Null(Find(json, "hidden"));
        Assert.Null(Find(json, "untracked"));
    }

    [Fact]
    public async Task GuestsStillCannotSeeWhatOnlyFriendsCan()
    {
        var friendsOnly = await Seed("friends-only", 90, friends: true);

        var publicList = await _client.GetFromJsonAsync<JsonElement>("/api/public/repos");
        var publicDetail = await _client.GetAsync($"/api/public/repos/{friendsOnly.Id}");

        Assert.Null(Find(publicList, "friends-only"));
        Assert.Equal(HttpStatusCode.NotFound, publicDetail.StatusCode);
    }

    [Fact]
    public async Task TheList_IsSortedBestFirst_WithUnscannedLast_AndCountsOpenIssuesPerRepo()
    {
        var low = await Seed("b-low", 20, isPublic: true);
        await Seed("a-high", 95, isPublic: true);
        await Seed("c-unscanned", null, friends: true);
        await AddIssue(low, "readme", Severity.Critical, "open one", _factory.Clock.Now);
        await AddIssue(low, "tests", Severity.Warning, "open two", _factory.Clock.Now);
        await AddIssue(low, "cicd", Severity.Warning, "fixed", _factory.Clock.Now.AddDays(-9), _factory.Clock.Now.AddDays(-1));

        var json = await GetJson("/api/friend/repos", await FriendSession());
        var names = json.GetProperty("repos").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();

        Assert.Equal(["a-high", "b-low", "c-unscanned"], names);
        Assert.Equal(2, Find(json, "b-low")!.Value.GetProperty("openIssues").GetInt32());
        Assert.Equal(0, Find(json, "a-high")!.Value.GetProperty("openIssues").GetInt32());
        Assert.Equal(JsonValueKind.Null, Find(json, "c-unscanned")!.Value.GetProperty("score").ValueKind);
    }

    [Fact]
    public async Task TheSummary_CoversWhatTheFriendCanSee()
    {
        var r1 = await Seed("s1", 90, isPublic: true);
        await Seed("s2", 60, friends: true);
        await Seed("s3", 10, isPublic: true);
        await Seed("s-hidden", 100);
        await AddIssue(r1, "readme", Severity.Info, "x", _factory.Clock.Now);

        var summary = (await GetJson("/api/friend/repos", await FriendSession())).GetProperty("summary");

        Assert.Equal(3, summary.GetProperty("repositoryCount").GetInt32());
        Assert.Equal(53, summary.GetProperty("averageScore").GetInt32()); // (90 + 60 + 10) / 3
        Assert.Equal(1, summary.GetProperty("passing").GetInt32());
        Assert.Equal(1, summary.GetProperty("warning").GetInt32());
        Assert.Equal(1, summary.GetProperty("critical").GetInt32());
        Assert.Equal(1, summary.GetProperty("openIssues").GetInt32());
    }

    [Fact]
    public async Task AnEmptySystem_IsEmptyNotAnError()
    {
        var summary = (await GetJson("/api/friend/repos", await FriendSession())).GetProperty("summary");

        Assert.Equal(0, summary.GetProperty("repositoryCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("averageScore").ValueKind);
    }

    // ---- the detail --------------------------------------------------------------------------------

    [Fact]
    public async Task Detail_ShowsTheChecksOfTheLatestScanOnly_WithReadableNames()
    {
        var repo = await Seed("detail", 70, friends: true);
        await Scan(repo, _factory.Clock.Now.AddDays(-7), 30, Check("readme", false, 0, 25, "OLD: No README found", Severity.Critical));
        await Scan(repo, _factory.Clock.Now, 70,
            Check("readme", true, 25, 25, "README is complete", Severity.Critical),
            Check("cicd", false, 0, 15, "No CI/CD configuration found"),
            Check("mystery", false, 5, 10, "Custom check"));

        var detail = await GetJson($"/api/friend/repos/{repo.Id}", await FriendSession());
        var checks = detail.GetProperty("checks").EnumerateArray().ToList();

        Assert.Equal(3, checks.Count);
        Assert.DoesNotContain(checks, c => c.GetProperty("message").GetString()!.StartsWith("OLD"));
        Assert.Equal("README", checks[0].GetProperty("name").GetString());
        Assert.Equal("CI/CD", checks[1].GetProperty("name").GetString());
        Assert.Equal("mystery", checks[2].GetProperty("name").GetString()); // unknown key falls back to itself
        Assert.Equal("Critical", checks[0].GetProperty("severity").GetString());
        Assert.Equal(15, checks[1].GetProperty("maxScore").GetInt32());
    }

    [Fact]
    public async Task Detail_ListsOpenIssuesMostSevereFirst_AndOnlyTheLatestFiveClosedOnes()
    {
        var repo = await Seed("issues", 40, friends: true);
        var now = _factory.Clock.Now;
        await AddIssue(repo, "tests", Severity.Warning, "warning", now.AddDays(-3));
        await AddIssue(repo, "readme", Severity.Critical, "critical", now.AddDays(-1));
        await AddIssue(repo, "description", Severity.Info, "info", now.AddDays(-5));
        for (var i = 1; i <= 7; i++)
            await AddIssue(repo, "cicd", Severity.Warning, $"closed-{i}", now.AddDays(-30), closedAt: now.AddDays(-i));

        var detail = await GetJson($"/api/friend/repos/{repo.Id}", await FriendSession());

        var open = detail.GetProperty("openIssues").EnumerateArray().Select(i => i.GetProperty("title").GetString()).ToList();
        Assert.Equal(["critical", "warning", "info"], open);
        var closed = detail.GetProperty("recentlyClosed").EnumerateArray().Select(i => i.GetProperty("title").GetString()).ToList();
        Assert.Equal(["closed-1", "closed-2", "closed-3", "closed-4", "closed-5"], closed);
        Assert.Equal(3, detail.GetProperty("repo").GetProperty("openIssues").GetInt32());
    }

    [Fact]
    public async Task Detail_KeepsTwelveScoresOfHistory_OldestFirst()
    {
        var repo = await Seed("history", 90, friends: true);
        for (var i = 0; i < 15; i++)
            await Scan(repo, _factory.Clock.Now.AddDays(-7 * (14 - i)), score: i);

        var detail = await GetJson($"/api/friend/repos/{repo.Id}", await FriendSession());
        var scores = detail.GetProperty("history").EnumerateArray().Select(p => p.GetProperty("score").GetInt32()).ToList();

        Assert.Equal(Enumerable.Range(3, 12), scores);
    }

    [Fact]
    public async Task Detail_ForARepoThatWasNeverScanned_IsEmptyNotAnError()
    {
        var repo = await Seed("fresh", null, friends: true);

        var detail = await GetJson($"/api/friend/repos/{repo.Id}", await FriendSession());

        Assert.Equal(0, detail.GetProperty("checks").GetArrayLength());
        Assert.Equal(0, detail.GetProperty("history").GetArrayLength());
        Assert.Equal(0, detail.GetProperty("openIssues").GetArrayLength());
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("untracked")]
    public async Task Detail_ForARepoAFriendMustNotSee_LooksJustLikeOneThatDoesNotExist(string kind)
    {
        var repo = kind == "hidden"
            ? await Seed("detail-hidden", 50)
            : await Seed("detail-untracked", 50, isPublic: true, friends: true, tracked: false);
        var session = await FriendSession();

        var hidden = await Get($"/api/friend/repos/{repo.Id}", session);
        var missing = await Get("/api/friend/repos/999999", session);

        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(await WithoutTrace(missing), await WithoutTrace(hidden));
    }

    private static async Task<string> WithoutTrace(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>();
        body!.Remove("traceId");
        return JsonSerializer.Serialize(body);
    }

    // ---- what they must never see ------------------------------------------------------------------

    [Fact]
    public async Task NothingAdministrativeLeaks_InTheListOrTheDetail()
    {
        var repo = await Seed("leak", 50, isPublic: true, friends: true);
        await Scan(repo, _factory.Clock.Now, 50, Check("readme", false, 0, 25, "No README"));
        await AddIssue(repo, "readme", Severity.Critical, "No README", _factory.Clock.Now);
        var session = await FriendSession();

        var raw = await (await Get("/api/friend/repos", session)).Content.ReadAsStringAsync()
                  + await (await Get($"/api/friend/repos/{repo.Id}", session)).Content.ReadAsStringAsync();

        foreach (var forbidden in new[]
                 {
                     "isPublic", "isFriendVisible", "isTracked", "gitHubId", "githubId", "gitHubIssueNumber",
                     "passcode", "codeHash", "rules", "minReadmeLength", "code\":\"readme.code",
                 })
            Assert.DoesNotContain($"\"{forbidden}", raw, StringComparison.OrdinalIgnoreCase);
    }
}

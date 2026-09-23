using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

public class PublicReposApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public PublicReposApiTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static int _nextGitHubId = 1;

    private static Repository NewRepo(string name, int? score, bool isPublic, bool isTracked = true,
        bool friendVisible = false) => new()
    {
        GitHubId = Interlocked.Increment(ref _nextGitHubId),
        Name = name,
        FullName = $"pero-grubac/{name}",
        Description = $"{name} description",
        Language = "C#",
        HtmlUrl = $"https://github.com/pero-grubac/{name}",
        IsPublic = isPublic,
        IsTracked = isTracked,
        IsFriendVisible = friendVisible,
        LatestScore = score,
        LastScannedAt = score is null ? null : new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero),
    };

    /// <summary>Each test uses its own uniquely named repos so they can share one database.</summary>
    private async Task<Repository> Seed(Repository repo)
    {
        await _factory.SeedAsync(async db => await db.Repositories.AddAsync(repo));
        return repo;
    }

    private async Task<JsonElement> GetJson(string url)
    {
        var response = await _client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement? Find(JsonElement list, string name) =>
        list.GetProperty("repos").EnumerateArray()
            .Where(r => r.GetProperty("name").GetString() == name)
            .Select(r => (JsonElement?)r)
            .FirstOrDefault();

    [Fact]
    public async Task List_ShowsPublicRepos_AndHidesEverythingElse()
    {
        await Seed(NewRepo("list-public", 90, isPublic: true));
        await Seed(NewRepo("list-hidden", 90, isPublic: false));
        await Seed(NewRepo("list-friends-only", 90, isPublic: false, friendVisible: true));
        await Seed(NewRepo("list-untracked", 90, isPublic: true, isTracked: false));

        var json = await GetJson("/api/public/repos");

        Assert.NotNull(Find(json, "list-public"));
        Assert.Null(Find(json, "list-hidden"));
        Assert.Null(Find(json, "list-friends-only"));
        Assert.Null(Find(json, "list-untracked"));
    }

    [Fact]
    public async Task List_ExposesScoreAndStatusAsReadableValues()
    {
        await Seed(NewRepo("status-passing", 85, isPublic: true));
        await Seed(NewRepo("status-warning", 55, isPublic: true));
        await Seed(NewRepo("status-critical", 10, isPublic: true));

        var json = await GetJson("/api/public/repos");

        Assert.Equal("Passing", Find(json, "status-passing")!.Value.GetProperty("status").GetString());
        Assert.Equal("Warning", Find(json, "status-warning")!.Value.GetProperty("status").GetString());
        Assert.Equal("Critical", Find(json, "status-critical")!.Value.GetProperty("status").GetString());
        Assert.Equal(85, Find(json, "status-passing")!.Value.GetProperty("score").GetInt32());
    }

    [Fact]
    public async Task List_NeverLeaksCheckDetailsOrAdminFields()
    {
        await Seed(NewRepo("leak-check", 40, isPublic: true, friendVisible: true));

        var raw = await _client.GetStringAsync("/api/public/repos");

        foreach (var forbidden in new[] { "checks", "issues", "isPublic", "isFriendVisible", "isTracked", "gitHubId", "rules" })
            Assert.DoesNotContain($"\"{forbidden}\"", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_IsSortedBestFirst_AndUnscannedReposComeLast()
    {
        await Seed(NewRepo("sort-b-low", 20, isPublic: true));
        await Seed(NewRepo("sort-a-high", 95, isPublic: true));
        await Seed(NewRepo("sort-c-none", null, isPublic: true));

        var json = await GetJson("/api/public/repos");
        var names = json.GetProperty("repos").EnumerateArray()
            .Select(r => r.GetProperty("name").GetString()!)
            .Where(n => n.StartsWith("sort-"))
            .ToList();

        Assert.Equal(["sort-a-high", "sort-b-low", "sort-c-none"], names);
        var unscanned = Find(json, "sort-c-none")!.Value;
        Assert.Equal(JsonValueKind.Null, unscanned.GetProperty("score").ValueKind);
        Assert.Equal(JsonValueKind.Null, unscanned.GetProperty("status").ValueKind);
    }

    [Fact]
    public async Task List_ResponsesAreCacheable()
    {
        var response = await _client.GetAsync("/api/public/repos");

        var cache = response.Headers.CacheControl;
        Assert.NotNull(cache);
        Assert.True(cache.Public);
        Assert.Equal(TimeSpan.FromMinutes(5), cache.MaxAge);
    }

    [Fact]
    public async Task Summary_CountsOnlyWhatAGuestCanSee()
    {
        // A dedicated host so the numbers are exact.
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        await factory.SeedAsync(async db =>
        {
            await db.Repositories.AddRangeAsync(
                NewRepo("s1", 90, isPublic: true),   // passing
                NewRepo("s2", 80, isPublic: true),   // passing
                NewRepo("s3", 60, isPublic: true),   // warning
                NewRepo("s4", 10, isPublic: true),   // critical
                NewRepo("s5", null, isPublic: true), // not scanned: counted as a repo, not in the average
                NewRepo("s6", 100, isPublic: false));
        });

        var summary = (await client.GetFromJsonAsync<JsonElement>("/api/public/repos")).GetProperty("summary");

        Assert.Equal(5, summary.GetProperty("repositoryCount").GetInt32());
        Assert.Equal(60, summary.GetProperty("averageScore").GetInt32()); // (90+80+60+10) / 4 = 60
        Assert.Equal(2, summary.GetProperty("passing").GetInt32());
        Assert.Equal(1, summary.GetProperty("warning").GetInt32());
        Assert.Equal(1, summary.GetProperty("critical").GetInt32());
    }

    [Fact]
    public async Task Summary_OfNothingIsEmptyNotAnError()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var summary = (await client.GetFromJsonAsync<JsonElement>("/api/public/repos")).GetProperty("summary");

        Assert.Equal(0, summary.GetProperty("repositoryCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("averageScore").ValueKind);
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("lastScanAt").ValueKind);
    }

    [Fact]
    public async Task Detail_ReturnsTheRepoWithItsHistoryOldestFirst()
    {
        var repo = await Seed(NewRepo("detail-history", 70, isPublic: true));
        await _factory.SeedAsync(async db =>
        {
            var run = new ScanRun { Status = ScanStatus.Completed };
            db.ScanRuns.Add(run);
            foreach (var (day, score) in new[] { (1, 40), (8, 55), (15, 70) })
                db.ScanResults.Add(new ScanResult
                {
                    ScanRun = run, RepositoryId = repo.Id, HealthScore = score,
                    ScannedAt = new DateTimeOffset(2026, 6, day, 8, 0, 0, TimeSpan.Zero),
                });
            await Task.CompletedTask;
        });

        var json = await GetJson($"/api/public/repos/{repo.Id}");

        Assert.Equal("detail-history", json.GetProperty("repo").GetProperty("name").GetString());
        var scores = json.GetProperty("history").EnumerateArray().Select(p => p.GetProperty("score").GetInt32());
        Assert.Equal([40, 55, 70], scores);
    }

    [Fact]
    public async Task Detail_KeepsOnlyTheLatestTwelveScans()
    {
        var repo = await Seed(NewRepo("detail-long", 90, isPublic: true));
        await _factory.SeedAsync(async db =>
        {
            var run = new ScanRun { Status = ScanStatus.Completed };
            db.ScanRuns.Add(run);
            for (var i = 0; i < 20; i++)
                db.ScanResults.Add(new ScanResult
                {
                    ScanRun = run, RepositoryId = repo.Id, HealthScore = i,
                    ScannedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero).AddDays(7 * i),
                });
            await Task.CompletedTask;
        });

        var json = await GetJson($"/api/public/repos/{repo.Id}");
        var scores = json.GetProperty("history").EnumerateArray().Select(p => p.GetProperty("score").GetInt32()).ToList();

        Assert.Equal(12, scores.Count);
        Assert.Equal(8, scores.First());  // the 12 newest are scans 8..19
        Assert.Equal(19, scores.Last());
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("friends-only")]
    [InlineData("untracked")]
    public async Task Detail_ForARepoAGuestMustNotSee_IsIndistinguishableFromMissing(string kind)
    {
        var repo = await Seed(kind switch
        {
            "hidden" => NewRepo("detail-hidden", 50, isPublic: false),
            "friends-only" => NewRepo("detail-friends", 50, isPublic: false, friendVisible: true),
            _ => NewRepo("detail-untracked", 50, isPublic: true, isTracked: false),
        });

        var hidden = await _client.GetAsync($"/api/public/repos/{repo.Id}");
        var missing = await _client.GetAsync("/api/public/repos/999999");

        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(await WithoutTraceId(missing), await WithoutTraceId(hidden));
    }

    /// <summary>The body of an error response minus the per-request trace id, which is unique by design.</summary>
    private static async Task<string> WithoutTraceId(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>();
        body!.Remove("traceId");
        return JsonSerializer.Serialize(body);
    }

    [Fact]
    public async Task Detail_NeverLeaksCheckResults()
    {
        var repo = await Seed(NewRepo("detail-leak", 50, isPublic: true));
        await _factory.SeedAsync(async db =>
        {
            var run = new ScanRun { Status = ScanStatus.Completed };
            db.ScanRuns.Add(run);
            db.ScanResults.Add(new ScanResult
            {
                ScanRun = run, RepositoryId = repo.Id, HealthScore = 50,
                CheckResults = [new CheckResult { CheckerKey = "readme", Code = "readme.missing", Message = "SECRET-DETAIL" }],
            });
            await Task.CompletedTask;
        });

        var raw = await _client.GetStringAsync($"/api/public/repos/{repo.Id}");

        Assert.DoesNotContain("SECRET-DETAIL", raw);
        Assert.DoesNotContain("readme.missing", raw);
    }
}

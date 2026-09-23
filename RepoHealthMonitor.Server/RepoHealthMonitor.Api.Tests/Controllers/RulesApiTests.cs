using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

public class RulesApiTests : AdminApiTestBase
{
    private static object Rules(
        int minReadmeLength = 200, int inactiveAfterDays = 180, string[]? sections = null, Dictionary<string, object>? checks = null) => new
    {
        minReadmeLength,
        inactiveAfterDays,
        requiredReadmeSections = sections ?? ["description", "installation", "usage"],
        checks = checks ?? [],
    };

    // ---- who may call it ---------------------------------------------------------------------------

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/admin/rules" },
        { "PUT", "/api/admin/rules" },
        { "GET", "/api/admin/rules/repos/1" },
        { "PUT", "/api/admin/rules/repos/1" },
        { "DELETE", "/api/admin/rules/repos/1" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Guests_AreTurnedAway(string method, string url)
    {
        var body = method == "PUT" ? Rules() : null;

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(new HttpMethod(method), url, json: body)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Friends_AreForbidden(string method, string url)
    {
        var body = method == "PUT" ? Rules() : null;

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(new HttpMethod(method), url, await Friend(), body)).StatusCode);
    }

    [Fact]
    public async Task ChangingRules_NeedsTheCsrfHeader()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, "/api/admin/rules", Admin, Rules(), csrf: false)).StatusCode);
    }

    // ---- global rules ------------------------------------------------------------------------------

    [Fact]
    public async Task Get_StartsWithTheDefaults_AndListsWhichSectionsCanBeRequired()
    {
        var json = await GetJson("/api/admin/rules");
        var rules = json.GetProperty("rules");

        Assert.Equal(200, rules.GetProperty("minReadmeLength").GetInt32());
        Assert.Equal(180, rules.GetProperty("inactiveAfterDays").GetInt32());
        Assert.Equal(["description", "installation", "usage"], rules.GetProperty("requiredReadmeSections").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(0, rules.GetProperty("checks").EnumerateObject().Count());
        Assert.Equal(["description", "installation", "usage", "license"], json.GetProperty("availableSections").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(0, json.GetProperty("overrides").GetArrayLength());
    }

    [Fact]
    public async Task Put_SavesTheRules_AndGetReturnsThem()
    {
        var response = await Put("/api/admin/rules", Rules(minReadmeLength: 500, inactiveAfterDays: 90, sections: ["usage", "license"]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rules = (await GetJson("/api/admin/rules")).GetProperty("rules");
        Assert.Equal(500, rules.GetProperty("minReadmeLength").GetInt32());
        Assert.Equal(90, rules.GetProperty("inactiveAfterDays").GetInt32());
        Assert.Equal(["usage", "license"], rules.GetProperty("requiredReadmeSections").EnumerateArray().Select(s => s.GetString()));
    }

    [Fact]
    public async Task Put_KeepsOnlyWhatDiffersFromTheCheckersOwnDefaults()
    {
        var checks = new Dictionary<string, object>
        {
            ["readme"] = new { enabled = true, maxScore = 25, severity = "Critical" }, // exactly the defaults: nothing to store
            ["tests"] = new { enabled = false },                                        // switched off
            ["cicd"] = new { enabled = true, maxScore = 30, severity = "Warning" },     // only the weight differs (severity is the default)
            ["license"] = new { enabled = true, severity = "Info" },                    // only the severity differs
        };

        var saved = await (await Put("/api/admin/rules", Rules(checks: checks))).Content.ReadFromJsonAsync<JsonElement>();
        var stored = saved.GetProperty("checks");

        Assert.False(stored.TryGetProperty("readme", out _));
        Assert.False(stored.GetProperty("tests").GetProperty("enabled").GetBoolean());
        Assert.Equal(30, stored.GetProperty("cicd").GetProperty("maxScore").GetInt32());
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("cicd").GetProperty("severity").ValueKind);
        Assert.Equal("Info", stored.GetProperty("license").GetProperty("severity").GetString());
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("license").GetProperty("maxScore").ValueKind);
    }

    [Fact]
    public async Task Put_ReplacesEarlierChecksInsteadOfAddingToThem()
    {
        await Put("/api/admin/rules", Rules(checks: new() { ["tests"] = new { enabled = false } }));

        await Put("/api/admin/rules", Rules(checks: new() { ["cicd"] = new { enabled = false } }));

        var stored = (await GetJson("/api/admin/rules")).GetProperty("rules").GetProperty("checks");
        Assert.False(stored.TryGetProperty("tests", out _));
        Assert.True(stored.TryGetProperty("cicd", out _));
    }

    [Fact]
    public async Task Put_AcceptsNoRequiredSectionsAndNoMinimumLength()
    {
        var response = await Put("/api/admin/rules", Rules(minReadmeLength: 0, sections: []));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static TheoryData<string, object> InvalidRules => new()
    {
        { "negative README length", Rules(minReadmeLength: -1) },
        { "absurd README length", Rules(minReadmeLength: 20001) },
        { "zero inactivity days", Rules(inactiveAfterDays: 0) },
        { "ten years plus a day", Rules(inactiveAfterDays: 3651) },
        { "weight of zero", Rules(checks: new() { ["tests"] = new { enabled = true, maxScore = 0 } }) },
        { "weight over 100", Rules(checks: new() { ["tests"] = new { enabled = true, maxScore = 101 } }) },
        { "unknown section", Rules(sections: ["usage", "screenshots"]) },
        { "section listed twice", Rules(sections: ["usage", "usage"]) },
        { "unknown check", Rules(checks: new() { ["telepathy"] = new { enabled = true } }) },
        { "unknown severity", Rules(checks: new() { ["tests"] = new { enabled = true, severity = "Catastrophic" } }) },
        // Warning (1) | Critical (2) = 3, which is no severity. (Warning,Info would be 1 | 0 = Warning, a valid one.)
        { "two severities combined", Rules(checks: new() { ["tests"] = new { enabled = true, severity = "Warning,Critical" } }) },
    };

    [Theory]
    [MemberData(nameof(InvalidRules))]
    public async Task Put_RejectsInvalidRules_AndChangesNothing(string why, object rules)
    {
        _ = why;

        var response = await Put("/api/admin/rules", rules);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var current = (await GetJson("/api/admin/rules")).GetProperty("rules");
        Assert.Equal(200, current.GetProperty("minReadmeLength").GetInt32());
    }

    [Fact]
    public async Task Put_RefusesToSwitchEveryCheckOff_BecauseNothingWouldBeScored()
    {
        var all = new[] { "readme", "license", "tests", "cicd", "gitignore", "activity", "description" }
            .ToDictionary(k => k, _ => (object)new { enabled = false });

        var response = await Put("/api/admin/rules", Rules(checks: all));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("At least one check", problem.GetProperty("errors").GetProperty("Checks")[0].GetString());
    }

    [Fact]
    public async Task Put_AllowsSwitchingOffAllButOneCheck()
    {
        var allButTests = new[] { "readme", "license", "cicd", "gitignore", "activity", "description" }
            .ToDictionary(k => k, _ => (object)new { enabled = false });

        Assert.Equal(HttpStatusCode.OK, (await Put("/api/admin/rules", Rules(checks: allButTests))).StatusCode);
    }

    // ---- what a scan does with them ----------------------------------------------------------------

    [Fact]
    public async Task ASavedGlobalRule_ShapesTheNextScan()
    {
        Factory.GitHub.Add(1, "alpha", GoodData("alpha") with { ReadmeContent = null }); // no README: one failing check
        await ScanAndWait();
        Assert.True(await OpenIssueExists("alpha", "readme"));

        await Put("/api/admin/rules", Rules(checks: new() { ["readme"] = new { enabled = false } }));
        await ScanAndWait();

        Assert.False(await OpenIssueExists("alpha", "readme"));   // no longer checked, so its issue closed
        Assert.Equal(6, await CheckCountOfLatestScan("alpha"));   // seven checks, one switched off
    }

    [Fact]
    public async Task ARepoOverride_AppliesToThatRepoOnly_AndReplacesTheGlobalRulesCompletely()
    {
        Factory.GitHub.Add(1, "alpha", GoodData("alpha") with { ReadmeContent = "# Demo\nshort" });
        Factory.GitHub.Add(2, "beta", GoodData("beta") with { ReadmeContent = "# Demo\nshort" });
        await Put("/api/admin/rules", Rules(minReadmeLength: 5000));
        await ScanAndWait();
        var alphaId = await IdOf("alpha");

        // Alpha gets its own rules, with a low bar. Beta keeps following the global one.
        await Put($"/api/admin/rules/repos/{alphaId}", Rules(minReadmeLength: 10, sections: []));
        await ScanAndWait();

        Assert.False(await OpenIssueExists("alpha", "readme"));  // the short README now passes alpha's own rules
        Assert.True(await OpenIssueExists("beta", "readme"));    // and still fails the global 5000-character bar
    }

    // ---- per repository ----------------------------------------------------------------------------

    [Fact]
    public async Task ARepoWithoutOverrides_FollowsTheGlobalRules()
    {
        var repo = await Repo("plain");
        await Put("/api/admin/rules", Rules(minReadmeLength: 777));

        var json = await GetJson($"/api/admin/rules/repos/{repo.Id}");

        Assert.False(json.GetProperty("isCustom").GetBoolean());
        Assert.Equal(777, json.GetProperty("rules").GetProperty("minReadmeLength").GetInt32());
        Assert.Equal(777, json.GetProperty("globalRules").GetProperty("minReadmeLength").GetInt32());
    }

    [Fact]
    public async Task AnOverride_IsStoredForThatRepoOnly_AndListedWithTheGlobalRules()
    {
        var mine = await Repo("mine");
        var other = await Repo("other");

        var saved = await Put($"/api/admin/rules/repos/{mine.Id}", Rules(minReadmeLength: 42));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var mineRules = await GetJson($"/api/admin/rules/repos/{mine.Id}");
        Assert.True(mineRules.GetProperty("isCustom").GetBoolean());
        Assert.Equal(42, mineRules.GetProperty("rules").GetProperty("minReadmeLength").GetInt32());
        Assert.Equal(200, mineRules.GetProperty("globalRules").GetProperty("minReadmeLength").GetInt32());
        Assert.False((await GetJson($"/api/admin/rules/repos/{other.Id}")).GetProperty("isCustom").GetBoolean());
        Assert.Equal(200, (await GetJson("/api/admin/rules")).GetProperty("rules").GetProperty("minReadmeLength").GetInt32());
    }

    [Fact]
    public async Task TheGlobalListNamesTheReposWithOwnRules_SortedByName()
    {
        var zed = await Repo("zed");
        var alpha = await Repo("Alpha");
        await Repo("plain");
        await Put($"/api/admin/rules/repos/{zed.Id}", Rules());
        await Put($"/api/admin/rules/repos/{alpha.Id}", Rules());

        var overrides = (await GetJson("/api/admin/rules")).GetProperty("overrides");

        Assert.Equal(["Alpha", "zed"], Names(overrides, "repositoryName"));
    }

    [Fact]
    public async Task SavingAnOverrideTwice_UpdatesIt_NeverDuplicatesIt()
    {
        var repo = await Repo("twice");
        await Put($"/api/admin/rules/repos/{repo.Id}", Rules(minReadmeLength: 10));

        await Put($"/api/admin/rules/repos/{repo.Id}", Rules(minReadmeLength: 20));

        using var scope = Factory.Services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().RuleConfigs.Where(r => r.RepositoryId == repo.Id).ToListAsync();
        Assert.Equal(20, Assert.Single(rows).MinReadmeLength);
    }

    [Fact]
    public async Task ResettingARepo_GoesBackToTheGlobalRules_AndIsHarmlessTwice()
    {
        var repo = await Repo("reset");
        await Put($"/api/admin/rules/repos/{repo.Id}", Rules(minReadmeLength: 10));

        var first = await Send(HttpMethod.Delete, $"/api/admin/rules/repos/{repo.Id}", Admin);
        var second = await Send(HttpMethod.Delete, $"/api/admin/rules/repos/{repo.Id}", Admin);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.False((await GetJson($"/api/admin/rules/repos/{repo.Id}")).GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public async Task ResettingOneRepo_LeavesTheOthersOverridesAlone()
    {
        var a = await Repo("a");
        var b = await Repo("b");
        await Put($"/api/admin/rules/repos/{a.Id}", Rules(minReadmeLength: 10));
        await Put($"/api/admin/rules/repos/{b.Id}", Rules(minReadmeLength: 20));

        await Send(HttpMethod.Delete, $"/api/admin/rules/repos/{a.Id}", Admin);

        Assert.True((await GetJson($"/api/admin/rules/repos/{b.Id}")).GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public async Task ForAnUnknownRepo_EveryRepoRuleEndpointIsNotFound()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/admin/rules/repos/99999", Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put("/api/admin/rules/repos/99999", Rules())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Delete, "/api/admin/rules/repos/99999", Admin)).StatusCode);
    }

    [Fact]
    public async Task AnInvalidOverride_IsRejectedLikeInvalidGlobalRules()
    {
        var repo = await Repo("bad");

        Assert.Equal(HttpStatusCode.BadRequest, (await Put($"/api/admin/rules/repos/{repo.Id}", Rules(sections: ["nonsense"]))).StatusCode);
        Assert.False((await GetJson($"/api/admin/rules/repos/{repo.Id}")).GetProperty("isCustom").GetBoolean());
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private async Task<int> IdOf(string name)
    {
        var repos = (await GetJson("/api/admin/repos")).GetProperty("repos").EnumerateArray();
        return repos.First(r => r.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();
    }

    private async Task<bool> OpenIssueExists(string repoName, string checkKey)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Issues.AnyAsync(i => i.Repository.Name == repoName && i.CheckerKey == checkKey && i.ClosedAt == null);
    }

    private async Task<int> CheckCountOfLatestScan(string repoName)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var latest = await db.ScanResults.Where(s => s.Repository.Name == repoName).OrderByDescending(s => s.ScannedAt).ThenByDescending(s => s.Id).FirstAsync();
        return await db.CheckResults.CountAsync(c => c.ScanResultId == latest.Id);
    }
}

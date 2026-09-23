using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

/// <summary>
/// Repositories that are private on GitHub. The one promise: nobody but the admin ever sees them. It is tested at
/// every layer separately, including with the database deliberately put into a state the code never creates.
/// </summary>
public class PrivateRepositoriesApiTests : AdminApiTestBase
{
    private Task<HttpResponseMessage> SetOne(int id, object change) => Put($"/api/admin/repos/{id}/visibility", change);
    private Task<HttpResponseMessage> SetMany(object change) => Put("/api/admin/repos/visibility", change);

    private async Task<List<string>> GuestSees() =>
        Names((await Client.GetFromJsonAsync<JsonElement>("/api/public/repos")).GetProperty("repos")).ToList();

    private async Task<List<string>> FriendSees()
    {
        var response = await Send(HttpMethod.Get, "/api/friend/repos", await Friend());
        return Names((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repos")).ToList();
    }

    private async Task<JsonElement> AdminRepo(int id) =>
        (await GetJson("/api/admin/repos")).GetProperty("repos").EnumerateArray().First(r => r.GetProperty("id").GetInt32() == id);

    /// <summary>Puts a repository in the shared state the code refuses to create, as a bug or a manual edit could.</summary>
    private Task ForceShared(Repository repo, bool isPublic = true, bool friends = true) =>
        Factory.SeedAsync(async db =>
        {
            var row = await db.Repositories.FindAsync(repo.Id);
            row!.IsPublic = isPublic;
            row.IsFriendVisible = friends;
        });

    // ---- sharing is refused ------------------------------------------------------------------------

    [Theory]
    [InlineData("Public")]
    [InlineData("Friends")]
    public async Task A_private_repository_cannot_be_made_public_or_friends_only(string audience)
    {
        var secret = await Repo("secret", 90, isPrivate: true);

        var response = await SetOne(secret.Id, new { audience });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("secret", problem.GetProperty("detail").GetString());
        Assert.Contains("Nothing was changed", problem.GetProperty("detail").GetString());

        var stored = await AdminRepo(secret.Id);
        Assert.False(stored.GetProperty("isPublic").GetBoolean());
        Assert.False(stored.GetProperty("isFriendVisible").GetBoolean());
        Assert.Empty(await GuestSees());
        Assert.Empty(await FriendSees());
    }

    [Fact]
    public async Task A_private_repository_can_still_be_hidden_and_stopped_or_started()
    {
        var secret = await Repo("secret", isPrivate: true);

        Assert.Equal(HttpStatusCode.OK, (await SetOne(secret.Id, new { audience = "Hidden" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetOne(secret.Id, new { isTracked = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetOne(secret.Id, new { isTracked = true, audience = "Hidden" })).StatusCode);
    }

    [Fact]
    public async Task A_bulk_change_that_includes_a_private_repository_changes_nothing_at_all()
    {
        var open = await Repo("open");
        var secret = await Repo("secret", isPrivate: true);
        var another = await Repo("another-secret", isPrivate: true);

        var response = await SetMany(new { ids = new[] { open.Id, secret.Id, another.Id }, audience = "Public" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var detail = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        Assert.Contains("another-secret, secret are private", detail); // both named, sorted
        Assert.False((await AdminRepo(open.Id)).GetProperty("isPublic").GetBoolean()); // the ordinary one was not changed either
        Assert.Empty(await GuestSees());
    }

    [Fact]
    public async Task A_bulk_change_to_hidden_is_fine_for_private_repositories()
    {
        var secret = await Repo("secret", isPrivate: true);
        var open = await Repo("open", audience: Audience.Public);

        var response = await SetMany(new { ids = new[] { open.Id, secret.Id }, audience = "Hidden" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await GuestSees());
    }

    [Fact]
    public async Task An_ordinary_repository_can_still_be_shared_next_to_a_private_one()
    {
        await Repo("secret", 90, isPrivate: true);
        var open = await Repo("open", 80);

        Assert.Equal(HttpStatusCode.OK, (await SetOne(open.Id, new { audience = "Public" })).StatusCode);

        Assert.Equal(["open"], await GuestSees());
    }

    // ---- reading is refused, even when the data says otherwise -------------------------------------

    [Fact]
    public async Task A_private_repository_never_reaches_guests_even_if_it_is_stored_as_public()
    {
        var secret = await Repo("secret", 90, isPrivate: true);
        await Repo("open", 80, audience: Audience.Public);
        await ForceShared(secret);

        Assert.Equal(["open"], await GuestSees());
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/api/public/repos/{secret.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_private_repository_never_reaches_friends_even_if_it_is_stored_as_shared()
    {
        var secret = await Repo("secret", 90, isPrivate: true);
        await Repo("open", 80, audience: Audience.Friends);
        await ForceShared(secret, isPublic: false, friends: true);
        var session = await Friend();

        var list = await Send(HttpMethod.Get, "/api/friend/repos", session);
        Assert.Equal(["open"], Names((await list.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repos")));
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/api/friend/repos/{secret.Id}", session)).StatusCode);
    }

    [Fact]
    public async Task The_public_response_never_contains_the_private_repository_anywhere()
    {
        var secret = await Repo("hush-hush-project", 90, isPrivate: true);
        await Repo("open", 80, audience: Audience.Public);
        await ForceShared(secret);

        var body = await Client.GetStringAsync("/api/public/repos");

        Assert.DoesNotContain("hush-hush-project", body);
    }

    // ---- what the admin sees -----------------------------------------------------------------------

    [Fact]
    public async Task The_admin_sees_private_repositories_marked_as_such_and_counted_separately()
    {
        var secret = await Repo("secret", 90, isPrivate: true);
        await Repo("open", 80, audience: Audience.Public);
        await Repo("plain", 70);

        var list = await GetJson("/api/admin/repos");

        Assert.True((await AdminRepo(secret.Id)).GetProperty("isPrivate").GetBoolean());
        var summary = list.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("private").GetInt32());
        Assert.Equal(1, summary.GetProperty("public").GetInt32());
        Assert.Equal(1, summary.GetProperty("hidden").GetInt32()); // "plain" only: the private one is not "hidden by choice"
        Assert.Equal(3, summary.GetProperty("tracked").GetInt32());
    }

    [Fact]
    public async Task Reports_label_a_private_repository_and_the_csv_says_private()
    {
        var secret = await Repo("secret", 90, isPrivate: true);
        await Factory.SeedAsync(async db =>
        {
            var run = new ScanRun { TriggerType = TriggerType.Scheduled, Status = ScanStatus.Completed, StartedAt = Now.AddHours(-1), RepositoriesScanned = 1 };
            db.ScanRuns.Add(run);
            db.ScanResults.Add(new ScanResult { ScanRun = run, RepositoryId = secret.Id, HealthScore = 90, ScannedAt = Now.AddHours(-1) });
            await Task.CompletedTask;
        });

        var report = await GetJson("/api/admin/reports");
        var csv = await (await Send(HttpMethod.Get, "/api/admin/reports/export.csv", Admin)).Content.ReadAsStringAsync();

        Assert.True(report.GetProperty("repos")[0].GetProperty("isPrivate").GetBoolean());
        Assert.Contains("secret,Private,Passing,90", csv);
    }

    // ---- through a real scan -----------------------------------------------------------------------

    [Fact]
    public async Task A_scan_reads_a_private_repository_and_keeps_it_away_from_everyone_but_the_admin()
    {
        Factory.GitHub.Add(1, "secret", GoodData("secret"), isPrivate: true);
        Factory.GitHub.Repos[0] = FakeGitHubClient.Info(1, "secret", description: "confidential plans", isPrivate: true);
        Factory.GitHub.Add(2, "open", GoodData("open"));

        await ScanAndWait();

        var repos = (await GetJson("/api/admin/repos")).GetProperty("repos").EnumerateArray().ToList();
        var secret = repos.Single(r => r.GetProperty("name").GetString() == "secret");
        Assert.True(secret.GetProperty("isPrivate").GetBoolean());
        Assert.True(secret.GetProperty("isTracked").GetBoolean());
        Assert.Equal(100, secret.GetProperty("score").GetInt32()); // it really was scanned
        Assert.Equal(JsonValueKind.Null, secret.GetProperty("description").ValueKind); // and its description was not kept
        Assert.False(secret.GetProperty("isPublic").GetBoolean());

        // The admin then shares everything they can. Only the ordinary repository is shared.
        var ids = repos.Select(r => r.GetProperty("id").GetInt32()).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await SetMany(new { ids, audience = "Public" })).StatusCode);
        var open = repos.Single(r => r.GetProperty("name").GetString() == "open").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await SetOne(open, new { audience = "Public" })).StatusCode);

        Assert.Equal(["open"], await GuestSees());
        Assert.Equal(["open"], await FriendSees());
    }

    // ---- turning private later ---------------------------------------------------------------------

    [Fact]
    public async Task A_repository_that_turns_private_is_pulled_from_guests_and_friends_by_the_next_scan()
    {
        Factory.GitHub.Add(1, "shifty", GoodData("shifty"));
        await ScanAndWait();
        var id = (await GetJson("/api/admin/repos")).GetProperty("repos")[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await SetOne(id, new { audience = "Public" })).StatusCode);
        Assert.Equal(["shifty"], await GuestSees());

        // The owner makes it private on GitHub.
        Factory.GitHub.Repos[0] = FakeGitHubClient.Info(1, "shifty", isPrivate: true);
        await ScanAndWait();

        Assert.Empty(await GuestSees());
        Assert.Empty(await FriendSees());
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/api/public/repos/{id}")).StatusCode);
        var repo = await AdminRepo(id);
        Assert.True(repo.GetProperty("isPrivate").GetBoolean());
        Assert.False(repo.GetProperty("isPublic").GetBoolean());
        Assert.True(repo.GetProperty("isTracked").GetBoolean()); // still monitored: it did not disappear
    }

    // ---- the switch that turns it all on -----------------------------------------------------------

    [Fact]
    public void Including_private_repositories_without_a_token_is_refused_at_startup()
    {
        using var factory = new ApiFactory().WithWebHostBuilder(b => b.UseSetting("GitHub:IncludePrivate", "true"));

        var failure = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("IncludePrivate", failure.ToString());
    }

    [Fact]
    public void Including_private_repositories_with_a_token_starts_normally()
    {
        using var factory = new ApiFactory().WithWebHostBuilder(b =>
        {
            b.UseSetting("GitHub:IncludePrivate", "true");
            b.UseSetting("GitHub:Token", "ghp_fake_token_for_tests");
        });

        using var client = factory.CreateClient();

        Assert.True(factory.Services.GetRequiredService<IOptions<GitHubOptions>>().Value.IncludePrivate);
    }

    [Fact]
    public void Private_repositories_are_left_out_unless_asked_for()
    {
        Assert.False(new GitHubOptions().IncludePrivate);
    }
}

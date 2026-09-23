using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Controllers;

public class VisibilityApiTests : AdminApiTestBase
{
    // ---- helpers -----------------------------------------------------------------------------------

    private Task<HttpResponseMessage> SetOne(int id, object change) => Put($"/api/admin/repos/{id}/visibility", change);
    private Task<HttpResponseMessage> SetMany(object change) => Put("/api/admin/repos/visibility", change);

    /// <summary>Names of the repositories a guest sees.</summary>
    private async Task<List<string>> GuestSees() =>
        Names((await Client.GetFromJsonAsync<JsonElement>("/api/public/repos")).GetProperty("repos")).ToList();

    /// <summary>Names of the repositories a friend sees.</summary>
    private async Task<List<string>> FriendSees()
    {
        var response = await Send(HttpMethod.Get, "/api/friend/repos", await Friend());
        return Names((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repos")).ToList();
    }

    private async Task<JsonElement> AdminRepo(int id) =>
        (await GetJson("/api/admin/repos")).GetProperty("repos").EnumerateArray().First(r => r.GetProperty("id").GetInt32() == id);

    // ---- who may call it ---------------------------------------------------------------------------

    [Fact]
    public async Task Guests_AreTurnedAway()
    {
        var repo = await Repo("r");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Put, $"/api/admin/repos/{repo.Id}/visibility", json: new { audience = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Put, "/api/admin/repos/visibility", json: new { ids = new[] { repo.Id }, audience = "Public" })).StatusCode);
        Assert.Empty(await GuestSees());
    }

    [Fact]
    public async Task Friends_AreForbidden_SoTheyCannotWidenTheirOwnAccess()
    {
        var repo = await Repo("r", audience: Audience.Friends);
        var friend = await Friend();

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, $"/api/admin/repos/{repo.Id}/visibility", friend, new { audience = "Public" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, "/api/admin/repos/visibility", friend, new { ids = new[] { repo.Id }, audience = "Public" })).StatusCode);
        Assert.Empty(await GuestSees());
    }

    [Fact]
    public async Task ChangingVisibility_NeedsTheCsrfHeader()
    {
        var repo = await Repo("r");

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, $"/api/admin/repos/{repo.Id}/visibility", Admin, new { audience = "Public" }, csrf: false)).StatusCode);
        Assert.Empty(await GuestSees());
    }

    // ---- one repository ----------------------------------------------------------------------------

    [Fact]
    public async Task MakingARepoPublic_ShowsItToGuestsAndFriends()
    {
        var repo = await Repo("shown", 80);

        var response = await SetOne(repo.Id, new { audience = "Public" });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Public", body.GetProperty("audience").GetString());
        Assert.Contains("shown", await GuestSees());
        Assert.Contains("shown", await FriendSees());
    }

    [Fact]
    public async Task MakingARepoFriendsOnly_ShowsItToFriendsButNotGuests()
    {
        var repo = await Repo("friendly", 80);

        await SetOne(repo.Id, new { audience = "Friends" });

        Assert.DoesNotContain("friendly", await GuestSees());
        Assert.Contains("friendly", await FriendSees());
    }

    [Fact]
    public async Task HidingARepo_RemovesItFromGuestsAndFriends()
    {
        var repo = await Repo("gone", 80, Audience.Public);
        Assert.Contains("gone", await GuestSees());

        await SetOne(repo.Id, new { audience = "Hidden" });

        Assert.DoesNotContain("gone", await GuestSees());
        Assert.DoesNotContain("gone", await FriendSees());
    }

    [Fact]
    public async Task EachAudienceIsExactlyOneStateOfTheFlags_SoNoContradictionCanBeStored()
    {
        var repo = await Repo("flags", 80);

        foreach (var (audience, isPublic, isFriend) in new[] { ("Public", true, false), ("Friends", false, true), ("Hidden", false, false), ("Friends", false, true), ("Public", true, false) })
        {
            await SetOne(repo.Id, new { audience });
            var admin = await AdminRepo(repo.Id);
            Assert.Equal(isPublic, admin.GetProperty("isPublic").GetBoolean());
            Assert.Equal(isFriend, admin.GetProperty("isFriendVisible").GetBoolean());
        }
    }

    [Fact]
    public async Task StoppingToTrackARepo_HidesItEverywhere_AndTrackingAgainRestoresItsAudience()
    {
        var repo = await Repo("paused", 80, Audience.Public);

        await SetOne(repo.Id, new { isTracked = false });
        Assert.DoesNotContain("paused", await GuestSees());
        Assert.DoesNotContain("paused", await FriendSees());

        await SetOne(repo.Id, new { isTracked = true });
        Assert.Contains("paused", await GuestSees());
    }

    [Fact]
    public async Task ChangingOnlyTheAudience_LeavesTrackingAlone_AndTheOtherWayRound()
    {
        var repo = await Repo("independent", 80, Audience.Friends, tracked: false);

        await SetOne(repo.Id, new { audience = "Public" });
        var afterAudience = await AdminRepo(repo.Id);
        Assert.False(afterAudience.GetProperty("isTracked").GetBoolean());
        Assert.True(afterAudience.GetProperty("isPublic").GetBoolean());

        await SetOne(repo.Id, new { isTracked = true });
        Assert.True((await AdminRepo(repo.Id)).GetProperty("isPublic").GetBoolean());
    }

    [Fact]
    public async Task BothAtOnce_AppliesBoth()
    {
        var repo = await Repo("both", 80, tracked: false);

        var body = await (await SetOne(repo.Id, new { audience = "Public", isTracked = true })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(body.GetProperty("isTracked").GetBoolean());
        Assert.Equal("Public", body.GetProperty("audience").GetString());
        Assert.Contains("both", await GuestSees());
    }

    [Fact]
    public async Task AChangeWithNothingInIt_IsRejected()
    {
        var repo = await Repo("r");

        var response = await SetOne(repo.Id, new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("Everyone")]
    [InlineData("Public,Friends")]
    [InlineData("")]
    public async Task AnUnknownAudience_IsRejected_AndChangesNothing(string audience)
    {
        var repo = await Repo("r", 80, Audience.Public);

        var response = await SetOne(repo.Id, new { audience });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("r", await GuestSees());
    }

    [Fact]
    public async Task TheAudienceName_IsMatchedIgnoringCase()
    {
        var repo = await Repo("lenient", 80);

        Assert.Equal(HttpStatusCode.OK, (await SetOne(repo.Id, new { audience = "public" })).StatusCode);
        Assert.Contains("lenient", await GuestSees());
    }

    [Fact]
    public async Task AnUnknownRepo_IsNotFound()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await SetOne(99999, new { audience = "Public" })).StatusCode);
    }

    // ---- several at once ---------------------------------------------------------------------------

    [Fact]
    public async Task ABulkChange_AppliesToEveryChosenRepoAndNoOthers()
    {
        var a = await Repo("a", 80);
        var b = await Repo("b", 80);
        await Repo("untouched", 80);

        var response = await SetMany(new { ids = new[] { a.Id, b.Id }, audience = "Public" });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, body.GetProperty("updated").GetInt32());
        Assert.Equal(["a", "b"], (await GuestSees()).Order());
    }

    [Fact]
    public async Task ABulkChange_IsAllOrNothing_IfAnyIdIsUnknown()
    {
        var real = await Repo("real", 80);

        var response = await SetMany(new { ids = new[] { real.Id, 99999 }, audience = "Public" });
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("99999", problem.GetProperty("detail").GetString());
        Assert.Contains("Nothing was changed", problem.GetProperty("detail").GetString());
        Assert.Empty(await GuestSees());
    }

    [Fact]
    public async Task ABulkChange_ToleratesTheSameIdTwice()
    {
        var repo = await Repo("dup", 80);

        var body = await (await SetMany(new { ids = new[] { repo.Id, repo.Id, repo.Id }, audience = "Friends" })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, body.GetProperty("updated").GetInt32());
    }

    [Fact]
    public async Task ABulkChange_CanStopTrackingSeveralReposAtOnce()
    {
        var a = await Repo("a", 80, Audience.Public);
        var b = await Repo("b", 80, Audience.Public);

        await SetMany(new { ids = new[] { a.Id, b.Id }, isTracked = false });

        Assert.Empty(await GuestSees());
    }

    [Theory]
    [InlineData("empty list")]
    [InlineData("too many")]
    [InlineData("nothing to change")]
    public async Task ABulkChange_RejectsNonsense(string kind)
    {
        var repo = await Repo("r", 80, Audience.Public);
        object body = kind switch
        {
            "empty list" => new { ids = Array.Empty<int>(), audience = "Hidden" },
            "too many" => new { ids = Enumerable.Range(1, 201).ToArray(), audience = "Hidden" },
            _ => new { ids = new[] { repo.Id } },
        };

        var response = await SetMany(body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("r", await GuestSees());
    }

    [Fact]
    public async Task TheAdminList_ReflectsChangesImmediately()
    {
        var repo = await Repo("watch", 80);

        await SetOne(repo.Id, new { audience = "Friends" });

        var summary = (await GetJson("/api/admin/repos")).GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("friendsOnly").GetInt32());
        Assert.Equal(0, summary.GetProperty("hidden").GetInt32());
    }
}

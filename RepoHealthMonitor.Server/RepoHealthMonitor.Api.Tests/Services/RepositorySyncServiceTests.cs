using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Services;

public class RepositorySyncServiceTests : IDisposable
{
    private readonly FakeGitHubClient _github = new();
    private readonly AppDbContext _db = TestDbContext.Create();

    private RepositorySyncService Sync => new(_github, _db);

    private static GitHubRepoInfo Info(long id, string name, bool fork = false, bool archived = false,
        string? description = "desc", bool isPrivate = false) => FakeGitHubClient.Info(id, name, fork, archived, description, isPrivate);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task NewRepos_AreAddedHiddenAndTracked()
    {
        _github.Repos.Add(Info(1, "alpha"));

        var result = await Sync.SyncAsync();

        Assert.Equal(new SyncResult(1, 0, 0), result);
        var repo = await _db.Repositories.SingleAsync();
        Assert.True(repo.IsTracked);
        Assert.False(repo.IsPublic);
        Assert.False(repo.IsFriendVisible);
    }

    [Fact]
    public async Task ForksAndArchivedRepos_StartUntracked()
    {
        _github.Repos.Add(Info(1, "forked", fork: true));
        _github.Repos.Add(Info(2, "old", archived: true));

        await Sync.SyncAsync();

        Assert.All(await _db.Repositories.ToListAsync(), r => Assert.False(r.IsTracked));
    }

    [Fact]
    public async Task Resync_UpdatesGitHubFieldsButKeepsAdminChoices()
    {
        _github.Repos.Add(Info(1, "alpha", description: "old"));
        await Sync.SyncAsync();
        var repo = await _db.Repositories.SingleAsync();
        repo.IsPublic = true;
        repo.IsTracked = false;
        await _db.SaveChangesAsync();

        _github.Repos[0] = Info(1, "alpha-renamed", description: "new");
        var result = await Sync.SyncAsync();

        Assert.Equal(new SyncResult(0, 1, 0), result);
        repo = await _db.Repositories.SingleAsync();
        Assert.Equal("alpha-renamed", repo.Name);
        Assert.Equal("new", repo.Description);
        Assert.True(repo.IsPublic);
        Assert.False(repo.IsTracked);
    }

    [Fact]
    public async Task RepoThatDisappears_IsUntrackedAndHiddenFromEveryone()
    {
        _github.Repos.Add(Info(1, "alpha"));
        await Sync.SyncAsync();
        var repo = await _db.Repositories.SingleAsync();
        repo.IsPublic = true;
        repo.IsFriendVisible = true;
        await _db.SaveChangesAsync();

        _github.Repos.Clear(); // deleted, or made private
        var result = await Sync.SyncAsync();

        Assert.Equal(new SyncResult(0, 0, 1), result);
        repo = await _db.Repositories.SingleAsync();
        Assert.False(repo.IsTracked);
        Assert.False(repo.IsPublic);
        Assert.False(repo.IsFriendVisible);
    }

    [Fact]
    public async Task AlreadyRemovedRepo_IsNotReportedAgain()
    {
        _github.Repos.Add(Info(1, "alpha"));
        await Sync.SyncAsync();
        _github.Repos.Clear();
        await Sync.SyncAsync();

        var second = await Sync.SyncAsync();

        Assert.Equal(new SyncResult(0, 0, 0), second);
    }

    // ---- private repositories ----------------------------------------------------------------------

    [Fact]
    public async Task ANewPrivateRepo_IsStoredHiddenWithoutItsDescription()
    {
        _github.Repos.Add(Info(1, "secret", description: "confidential plans", isPrivate: true));

        await Sync.SyncAsync();

        var repo = await _db.Repositories.SingleAsync();
        Assert.True(repo.IsPrivate);
        Assert.Null(repo.Description);
        Assert.False(repo.IsPublic);
        Assert.False(repo.IsFriendVisible);
        Assert.True(repo.IsTracked); // monitored like any other, it is only never shown
    }

    [Fact]
    public async Task ARepoThatTurnsPrivate_IsRemovedFromEveryAudienceInTheSameSync()
    {
        _github.Repos.Add(Info(1, "alpha", description: "public blurb"));
        await Sync.SyncAsync();
        var repo = await _db.Repositories.SingleAsync();
        repo.SetAudience(Audience.Public);
        await _db.SaveChangesAsync();

        _github.Repos[0] = Info(1, "alpha", description: "public blurb", isPrivate: true);
        var result = await Sync.SyncAsync();

        Assert.Equal(new SyncResult(0, 1, 0), result);
        repo = await _db.Repositories.SingleAsync();
        Assert.True(repo.IsPrivate);
        Assert.False(repo.IsPublic);
        Assert.False(repo.IsFriendVisible);
        Assert.Null(repo.Description); // the stored description is dropped too
        Assert.True(repo.IsTracked);
    }

    [Fact]
    public async Task AFriendsOnlyRepoThatTurnsPrivate_IsPulledFromFriendsToo()
    {
        _github.Repos.Add(Info(1, "alpha"));
        await Sync.SyncAsync();
        (await _db.Repositories.SingleAsync()).SetAudience(Audience.Friends);
        await _db.SaveChangesAsync();

        _github.Repos[0] = Info(1, "alpha", isPrivate: true);
        await Sync.SyncAsync();

        var repo = await _db.Repositories.SingleAsync();
        Assert.False(repo.IsFriendVisible);
        Assert.Equal(Audience.Hidden, repo.AudienceOf());
    }

    [Fact]
    public async Task ARepoThatBecomesPublicAgain_IsNotSharedAutomatically()
    {
        _github.Repos.Add(Info(1, "alpha", isPrivate: true));
        await Sync.SyncAsync();

        _github.Repos[0] = Info(1, "alpha", description: "now open", isPrivate: false);
        await Sync.SyncAsync();

        var repo = await _db.Repositories.SingleAsync();
        Assert.False(repo.IsPrivate);
        Assert.Equal("now open", repo.Description);
        Assert.Equal(Audience.Hidden, repo.AudienceOf()); // sharing stays the admin's decision
    }

    [Fact]
    public async Task ASyncedPrivateRepoRemainsPrivateAcrossSyncs()
    {
        _github.Repos.Add(Info(1, "secret", isPrivate: true));
        await Sync.SyncAsync();

        await Sync.SyncAsync();

        Assert.True((await _db.Repositories.SingleAsync()).IsPrivate);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Services;

/// <summary>Between weekly scans, a repository the owner made private must come off the public pages within the hour, not within the week.</summary>
public class RepositorySyncSchedulerTests : IDisposable
{
    private readonly ScanHarness _h = new();

    public void Dispose() => _h.Dispose();

    private RepositorySyncScheduler Create(bool enabled = true, int minutes = 60) => new(
        _h.Coordinator,
        _h.ScopeFactory,
        Options.Create(new ScannerOptions { Enabled = enabled, SyncEveryMinutes = minutes }),
        NullLogger<RepositorySyncScheduler>.Instance);

    private async Task<Repository> Stored() => await _h.WithDbAsync(db => db.Repositories.SingleAsync());

    private async Task MakePublicAndShared()
    {
        _h.GitHub.Repos.Add(FakeGitHubClient.Info(1, "alpha", description: "public blurb"));
        await Create().SyncOnceAsync();
        await _h.WithDbAsync(async db =>
        {
            var repo = await db.Repositories.SingleAsync();
            repo.SetAudience(Audience.Public);
            await db.SaveChangesAsync();
            return 0;
        });
    }

    [Fact]
    public async Task A_repository_that_turned_private_is_taken_off_the_public_pages_by_the_next_check()
    {
        await MakePublicAndShared();
        _h.GitHub.Repos[0] = FakeGitHubClient.Info(1, "alpha", description: "public blurb", isPrivate: true); // the owner changed it on GitHub

        var result = await Create().SyncOnceAsync();

        Assert.NotNull(result);
        var repo = await Stored();
        Assert.True(repo.IsPrivate);
        Assert.False(repo.IsPublic);
        Assert.False(repo.IsFriendVisible);
        Assert.Null(repo.Description);
    }

    [Fact]
    public async Task A_repository_that_disappeared_from_the_public_list_is_taken_off_too()
    {
        await MakePublicAndShared();
        _h.GitHub.Repos.Clear(); // deleted, or made private while private repositories are not being read

        await Create().SyncOnceAsync();

        var repo = await Stored();
        Assert.False(repo.IsPublic);
        Assert.False(repo.IsTracked);
    }

    [Fact]
    public async Task The_check_does_not_scan_anything()
    {
        await MakePublicAndShared();
        _h.GitHub.Data["alpha"] = _h.Good("alpha");

        await Create().SyncOnceAsync();
        await Create().SyncOnceAsync();

        Assert.Empty(await _h.WithDbAsync(db => db.ScanRuns.ToListAsync()));
        Assert.Empty(await _h.WithDbAsync(db => db.ScanResults.ToListAsync()));
    }

    [Fact]
    public async Task While_a_scan_is_running_the_check_stands_aside_because_the_scan_does_the_same_thing()
    {
        await MakePublicAndShared();
        _h.GitHub.Data["alpha"] = _h.Good("alpha");
        _h.GitHub.Blocker = new TaskCompletionSource();
        await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        await Task.Delay(100);
        Assert.NotNull(_h.Coordinator.CurrentRunId);

        try
        {
            // Without the guard the check would wait on the same blocked GitHub call, so a timeout means it did not stand aside.
            var result = await Create().SyncOnceAsync().WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Null(result);
        }
        finally
        {
            _h.GitHub.Blocker.SetResult();
            await _h.Coordinator.WaitUntilIdleAsync();
        }
    }

    [Fact]
    public async Task A_failing_check_does_not_throw_and_changes_nothing_so_a_github_outage_is_harmless()
    {
        await MakePublicAndShared();
        _h.GitHub.ListFails = true;

        var result = await Create().SyncOnceAsync();

        Assert.Null(result);
        var repo = await Stored();
        Assert.True(repo.IsPublic); // an outage must never hide (or reveal) anything by itself
        Assert.True(repo.IsTracked);
    }

    [Fact]
    public async Task It_does_nothing_at_all_when_the_scheduler_is_switched_off_or_the_interval_is_zero()
    {
        await MakePublicAndShared();
        _h.GitHub.Repos[0] = FakeGitHubClient.Info(1, "alpha", isPrivate: true);

        foreach (var scheduler in new[] { Create(enabled: false), Create(minutes: 0) })
        {
            await scheduler.StartAsync(CancellationToken.None);
            await Task.Delay(100);
            await scheduler.StopAsync(CancellationToken.None);
        }

        Assert.True((await Stored()).IsPublic); // still as it was: neither ran
    }

    [Fact]
    public void By_default_it_runs_every_hour_so_the_window_is_an_hour_not_a_week()
    {
        Assert.Equal(60, new ScannerOptions().SyncEveryMinutes);
    }
}

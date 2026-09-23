using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Services;

public class ScanCoordinatorTests : IDisposable
{
    private readonly ScanHarness _h = new();

    public ScanCoordinatorTests() => _h.GitHub.Add(1, "alpha", _h.Good("alpha"));

    public void Dispose() => _h.Dispose();

    private Task<ScanRun> RunOf(int id) => _h.WithDbAsync(db => db.ScanRuns.SingleAsync(r => r.Id == id));

    [Fact]
    public async Task Start_ReturnsTheRunIdAndTheScanCompletesInTheBackground()
    {
        var id = await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.NotNull(id);
        var run = await RunOf(id.Value);
        Assert.Equal(ScanStatus.Completed, run.Status);
        Assert.Equal(TriggerType.Manual, run.TriggerType);
        Assert.Equal(1, run.RepositoriesScanned);
        Assert.Null(_h.Coordinator.CurrentRunId);
    }

    [Fact]
    public async Task WhileAScanRuns_AnotherStartIsRefusedAndCreatesNothing()
    {
        _h.GitHub.Blocker = new TaskCompletionSource();

        var first = await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        var second = await _h.Coordinator.TryStartAsync(TriggerType.Scheduled);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.Equal(first, _h.Coordinator.CurrentRunId);
        Assert.Equal(ScanStatus.Running, (await RunOf(first.Value)).Status);
        Assert.Equal(1, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));

        _h.GitHub.Blocker.SetResult();
        await _h.Coordinator.WaitUntilIdleAsync();
        Assert.Equal(ScanStatus.Completed, (await RunOf(first.Value)).Status);
    }

    [Fact]
    public async Task AfterAScanFinishes_ANewOneCanStart()
    {
        var first = await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        await _h.Coordinator.WaitUntilIdleAsync();

        var second = await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.NotNull(second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task AFailedScan_StillReleasesTheLock()
    {
        _h.GitHub.ListFails = true;
        var failed = await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        await _h.Coordinator.WaitUntilIdleAsync();
        Assert.Equal(ScanStatus.Failed, (await RunOf(failed!.Value)).Status);

        _h.GitHub.ListFails = false;
        var retry = await _h.Coordinator.TryStartAsync(TriggerType.Manual);
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.NotNull(retry);
        Assert.Equal(ScanStatus.Completed, (await RunOf(retry.Value)).Status);
    }

    [Fact]
    public async Task InterruptedRuns_AreMarkedFailedAndFinishedRunsAreLeftAlone()
    {
        await _h.WithDbAsync(async db =>
        {
            db.ScanRuns.Add(new ScanRun { Status = ScanStatus.Running });
            db.ScanRuns.Add(new ScanRun { Status = ScanStatus.Completed, FinishedAt = _h.Clock.Now.AddDays(-1) });
            await db.SaveChangesAsync();
            return 0;
        });

        var fixedCount = await _h.Coordinator.MarkInterruptedRunsFailedAsync();

        Assert.Equal(1, fixedCount);
        var runs = await _h.WithDbAsync(db => db.ScanRuns.OrderBy(r => r.Id).ToListAsync());
        Assert.Equal(ScanStatus.Failed, runs[0].Status);
        Assert.Contains("Interrupted", runs[0].ErrorMessage);
        Assert.Equal(_h.Clock.Now, runs[0].FinishedAt);
        Assert.Equal(ScanStatus.Completed, runs[1].Status);
        Assert.Null(runs[1].ErrorMessage);
    }
}

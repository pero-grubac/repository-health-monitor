using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Services;

public class ScanSchedulerTests : IDisposable
{
    private readonly ScanHarness _h = new();

    public ScanSchedulerTests() => _h.GitHub.Add(1, "alpha", _h.Good("alpha"));

    public void Dispose() => _h.Dispose();

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) =>
        new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    [Theory]
    // 2026-06-01 is a Monday. Wednesday June 3 -> the following Monday.
    [InlineData(6, 3, 10, 0, DayOfWeek.Monday, 8, 6, 8, 8)]
    // Monday before the slot -> later the same day.
    [InlineData(6, 1, 7, 0, DayOfWeek.Monday, 8, 6, 1, 8)]
    // Exactly at the slot -> strictly after, so next week (no double fire).
    [InlineData(6, 1, 8, 0, DayOfWeek.Monday, 8, 6, 8, 8)]
    // Just after the slot -> next week.
    [InlineData(6, 1, 8, 1, DayOfWeek.Monday, 8, 6, 8, 8)]
    // Another day and hour.
    [InlineData(6, 3, 10, 0, DayOfWeek.Friday, 18, 6, 5, 18)]
    // Crossing a month boundary.
    [InlineData(6, 29, 9, 0, DayOfWeek.Monday, 8, 7, 6, 8)]
    public void NextRun_IsTheNextWeeklySlotStrictlyAfterNow(
        int month, int day, int hour, int minute, DayOfWeek slotDay, int slotHour,
        int expMonth, int expDay, int expHour)
    {
        var next = ScanScheduler.NextRun(Utc(month, day, hour, minute), slotDay, slotHour);

        Assert.Equal(Utc(expMonth, expDay, expHour), next);
    }

    [Theory]
    // Wednesday June 3 -> Monday June 1.
    [InlineData(6, 3, 10, 0, 6, 1)]
    // Monday before the slot -> the Monday before.
    [InlineData(6, 8, 7, 59, 6, 1)]
    // Exactly at the slot -> that slot.
    [InlineData(6, 8, 8, 0, 6, 8)]
    public void PreviousRun_IsTheLatestWeeklySlotAtOrBeforeNow(int month, int day, int hour, int minute, int expMonth, int expDay)
    {
        var previous = ScanScheduler.PreviousRun(Utc(month, day, hour, minute), DayOfWeek.Monday, 8);

        Assert.Equal(Utc(expMonth, expDay, 8), previous);
    }

    [Fact]
    public async Task Startup_ScansWhenTheLastGoodScanFinishedBeforeTheLatestSlot()
    {
        // Now is Wednesday June 3; the scan finished on Saturday, before Monday's slot, which was missed.
        await AddCompletedRun(daysAgo: 4);

        await _h.CreateScheduler(new ScannerOptions { StaleAfterDays = 7 }).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(2, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));
    }

    [Fact]
    public async Task Startup_ScansWhenWokenAtTheSameTimeEveryWeek()
    {
        // Woken just after the slot each week: last week's catch-up finished a few minutes after last week's wake, so it is
        // under 7 days old now. It still has to run, or a weekly wake would scan only every other week.
        _h.Clock.Now = Utc(6, 8, 8, 20);
        await _h.WithDbAsync(async db =>
        {
            db.ScanRuns.Add(new ScanRun { Status = ScanStatus.Completed, StartedAt = Utc(6, 1, 8, 22), FinishedAt = Utc(6, 1, 8, 25) });
            await db.SaveChangesAsync();
            return 0;
        });

        await _h.CreateScheduler(new ScannerOptions { StaleAfterDays = 7 }).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(2, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));
    }

    [Fact]
    public async Task Startup_ScansWhenNothingHasEverCompleted()
    {
        await _h.CreateScheduler(new ScannerOptions()).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        var run = await _h.WithDbAsync(db => db.ScanRuns.SingleAsync());
        Assert.Equal(TriggerType.Scheduled, run.TriggerType);
        Assert.Equal(ScanStatus.Completed, run.Status);
    }

    [Fact]
    public async Task Startup_ScansWhenTheLastGoodScanIsOlderThanTheLimit()
    {
        await AddCompletedRun(daysAgo: 8);

        await _h.CreateScheduler(new ScannerOptions { StaleAfterDays = 7 }).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(2, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));
    }

    [Fact]
    public async Task Startup_DoesNotScanWhenTheDataIsFresh()
    {
        await AddCompletedRun(daysAgo: 2);

        await _h.CreateScheduler(new ScannerOptions { StaleAfterDays = 7 }).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(1, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));
    }

    [Fact]
    public async Task Startup_DoesNotScanWhenCatchUpIsOff()
    {
        await _h.CreateScheduler(new ScannerOptions { CatchUpOnStartup = false }).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(0, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));
    }

    [Fact]
    public async Task AFailedScanDoesNotCountAsFresh()
    {
        await _h.WithDbAsync(async db =>
        {
            db.ScanRuns.Add(new ScanRun { Status = ScanStatus.Failed, FinishedAt = _h.Clock.Now.AddDays(-1) });
            await db.SaveChangesAsync();
            return 0;
        });

        await _h.CreateScheduler(new ScannerOptions()).StartupAsync();
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(1, await _h.WithDbAsync(db => db.ScanRuns.CountAsync(r => r.Status == ScanStatus.Completed)));
    }

    [Fact]
    public async Task Startup_CleansUpAnInterruptedRunBeforeAnythingElse()
    {
        await _h.WithDbAsync(async db =>
        {
            db.ScanRuns.Add(new ScanRun { Status = ScanStatus.Running });
            await db.SaveChangesAsync();
            return 0;
        });

        await _h.CreateScheduler(new ScannerOptions { CatchUpOnStartup = false }).StartupAsync();

        var run = await _h.WithDbAsync(db => db.ScanRuns.SingleAsync());
        Assert.Equal(ScanStatus.Failed, run.Status);
    }

    [Fact]
    public async Task ADisabledScheduler_DoesNothing()
    {
        var scheduler = _h.CreateScheduler(new ScannerOptions { Enabled = false });

        await scheduler.StartAsync(CancellationToken.None);
        await scheduler.StopAsync(CancellationToken.None);
        await _h.Coordinator.WaitUntilIdleAsync();

        Assert.Equal(0, await _h.WithDbAsync(db => db.ScanRuns.CountAsync()));
    }

    private sealed class BrokenScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("database unreachable");
    }

    [Fact]
    public async Task AFailureDuringStartupWork_DoesNotStopTheHost()
    {
        // The catch-up check needs a database scope; make that fail like an unreachable database would.
        var scheduler = _h.CreateScheduler(new ScannerOptions { CatchUpOnStartup = true }, new BrokenScopeFactory());

        await scheduler.StartAsync(CancellationToken.None);

        // Still alive and waiting for the next weekly slot, instead of faulted (which would stop the host).
        Assert.NotNull(scheduler.ExecuteTask);
        Assert.False(scheduler.ExecuteTask!.IsFaulted);
        Assert.False(scheduler.ExecuteTask.IsCompleted);

        await scheduler.StopAsync(CancellationToken.None);
    }

    private Task AddCompletedRun(int daysAgo) => _h.WithDbAsync(async db =>
    {
        db.ScanRuns.Add(new ScanRun
        {
            Status = ScanStatus.Completed,
            StartedAt = _h.Clock.Now.AddDays(-daysAgo),
            FinishedAt = _h.Clock.Now.AddDays(-daysAgo),
        });
        await db.SaveChangesAsync();
        return 0;
    });
}

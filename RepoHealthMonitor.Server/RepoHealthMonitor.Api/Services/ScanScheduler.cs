using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>Cleans up after crashes, catches up on a missed scan, then scans weekly.</summary>
public class ScanScheduler(
    ScanCoordinator coordinator,
    IServiceScopeFactory scopes,
    IOptions<ScannerOptions> options,
    TimeProvider clock,
    ILogger<ScanScheduler> log) : BackgroundService
{
    private ScannerOptions Options => options.Value;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!Options.Enabled)
        {
            log.LogInformation("Scan scheduler is disabled");
            return;
        }

        try
        {
            try
            {
                await StartupAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Most likely the database is briefly unreachable at boot. An unhandled exception here would
                // stop the whole host, so the public site would go down too. Log it and carry on: the
                // weekly schedule below still runs.
                log.LogError(ex, "Scheduler startup work failed, continuing with the weekly schedule");
            }

            while (!ct.IsCancellationRequested)
            {
                var next = NextRun(clock.GetUtcNow(), Options.WeeklyDay, Options.WeeklyHourUtc);
                log.LogInformation("Next scheduled scan at {Next:u}", next);
                await Task.Delay(next - clock.GetUtcNow(), clock, ct);

                await TryStartScheduledAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    /// <summary>Crash cleanup, then a catch-up scan when the data is stale. Public so it can be tested.</summary>
    public async Task StartupAsync(CancellationToken ct = default)
    {
        var interrupted = await coordinator.MarkInterruptedRunsFailedAsync(ct);
        if (interrupted > 0)
            log.LogWarning("Marked {Count} interrupted scan(s) as failed", interrupted);

        if (Options.CatchUpOnStartup && await IsStaleAsync(ct))
        {
            log.LogInformation("No scan completed since the last weekly slot or in the last {Days} days, scanning now", Options.StaleAfterDays);
            await TryStartScheduledAsync(ct);
        }
    }

    private async Task<bool> IsStaleAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var lastCompleted = await db.ScanRuns
            .Where(r => r.Status == ScanStatus.Completed)
            .MaxAsync(r => r.FinishedAt, ct);

        // The weekly slot counts on its own: a host that sleeps between visits is often woken at about the same time each
        // week, and then last week's scan, which finished a few minutes after that wake, is always just under 7 days old.
        var now = clock.GetUtcNow();
        return lastCompleted is null
            || lastCompleted < PreviousRun(now, Options.WeeklyDay, Options.WeeklyHourUtc)
            || now - lastCompleted > TimeSpan.FromDays(Options.StaleAfterDays);
    }

    private async Task TryStartScheduledAsync(CancellationToken ct)
    {
        try
        {
            if (await coordinator.TryStartAsync(TriggerType.Scheduled, ct) is null)
                log.LogInformation("Scheduled scan skipped, one is already running");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed start must not kill the scheduler, next week tries again.
            log.LogError(ex, "Could not start the scheduled scan");
        }
    }

    /// <summary>The latest occurrence of <paramref name="day"/> at <paramref name="hourUtc"/> at or before <paramref name="now"/>.</summary>
    public static DateTimeOffset PreviousRun(DateTimeOffset now, DayOfWeek day, int hourUtc) =>
        NextRun(now, day, hourUtc).AddDays(-7);

    /// <summary>The next occurrence of <paramref name="day"/> at <paramref name="hourUtc"/> strictly after <paramref name="now"/>.</summary>
    public static DateTimeOffset NextRun(DateTimeOffset now, DayOfWeek day, int hourUtc)
    {
        var utc = now.UtcDateTime;
        var candidate = new DateTime(utc.Year, utc.Month, utc.Day, hourUtc, 0, 0, DateTimeKind.Utc);
        candidate = candidate.AddDays(((int)day - (int)utc.DayOfWeek + 7) % 7);
        if (candidate <= utc)
            candidate = candidate.AddDays(7);
        return new DateTimeOffset(candidate);
    }
}

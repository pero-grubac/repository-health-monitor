using Microsoft.Extensions.Options;

namespace RepoHealthMonitor.Api.Services;

/// <summary>
/// Asks GitHub which repositories exist and which are private, every so often, between the weekly scans. Without it, a repository
/// the owner turned private would keep being shown to guests until the next scan: a week. This is one cheap list request (a
/// few per hundred repositories), and it does nothing else: no repository is scanned.
/// </summary>
public class RepositorySyncScheduler(
    ScanCoordinator coordinator,
    IServiceScopeFactory scopes,
    IOptions<ScannerOptions> options,
    ILogger<RepositorySyncScheduler> log) : BackgroundService
{
    private ScannerOptions Options => options.Value;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!Options.Enabled || Options.SyncEveryMinutes <= 0)
        {
            log.LogInformation("Repository privacy check is disabled");
            return;
        }

        try
        {
            // A short pause first, so starting the app does not begin with a burst of work.
            await Task.Delay(TimeSpan.FromSeconds(30), ct);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Options.SyncEveryMinutes));
            do
            {
                await SyncOnceAsync(ct);
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    /// <summary>One check. Public so it can be tested. Never throws: a failed check is tried again next time.</summary>
    public async Task<SyncResult?> SyncOnceAsync(CancellationToken ct = default)
    {
        // A scan already does exactly this at its start, so while one runs there is nothing to add.
        if (coordinator.CurrentRunId is not null)
            return null;

        try
        {
            using var scope = scopes.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<RepositorySyncService>().SyncAsync(ct);

            if (result.Removed > 0)
                log.LogInformation("Privacy check: {Count} repository(ies) are no longer public on GitHub and were taken off every audience", result.Removed);

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // GitHub being unreachable, or the database briefly down. Try again at the next tick.
            log.LogWarning(ex, "Repository privacy check failed, it will be tried again");
            return null;
        }
    }
}

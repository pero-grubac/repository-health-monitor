using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>
/// Starts scans in the background and guarantees only one runs at a time (in this process).
/// A request returns as soon as the run record exists; the scan itself continues on its own scope.
/// </summary>
public class ScanCoordinator(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider clock,
    ILogger<ScanCoordinator> log)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Task _running = Task.CompletedTask;

    /// <summary>The id of the scan in progress, or null when idle.</summary>
    public int? CurrentRunId { get; private set; }

    /// <summary>
    /// Starts a scan and returns its run id, or null when one is already running.
    /// Never blocks on the scan itself.
    /// </summary>
    public async Task<int?> TryStartAsync(TriggerType trigger, CancellationToken ct = default)
    {
        if (!await _gate.WaitAsync(0, ct))
            return null;

        try
        {
            int runId;
            using (var scope = scopes.CreateScope())
            {
                var run = await scope.ServiceProvider.GetRequiredService<ScannerService>().BeginAsync(trigger, ct);
                runId = run.Id;
            }

            CurrentRunId = runId;
            // Detached from the caller's request on purpose. Tied to app shutdown instead.
            _running = Task.Run(() => ExecuteAsync(runId));
            return runId;
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    private async Task ExecuteAsync(int runId)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ScannerService>()
                .ExecuteAsync(runId, lifetime.ApplicationStopping);
        }
        catch (OperationCanceledException)
        {
            log.LogInformation("Scan {RunId} stopped because the application is shutting down", runId);
        }
        catch (Exception ex)
        {
            // ScannerService records ordinary failures on the run itself; this is the last resort.
            log.LogError(ex, "Scan {RunId} crashed", runId);
        }
        finally
        {
            CurrentRunId = null;
            _gate.Release();
        }
    }

    /// <summary>Completes when no scan is running. Used by tests and by graceful shutdown.</summary>
    public Task WaitUntilIdleAsync() => _running;

    /// <summary>
    /// Marks runs still flagged Running as failed. Only a crash or restart can leave one behind,
    /// so call this at startup, before any new scan starts.
    /// </summary>
    public async Task<int> MarkInterruptedRunsFailedAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stuck = await db.ScanRuns.Where(r => r.Status == ScanStatus.Running).ToListAsync(ct);
        foreach (var run in stuck)
        {
            run.Status = ScanStatus.Failed;
            run.ErrorMessage = "Interrupted: the server stopped during this scan";
            run.FinishedAt = clock.GetUtcNow();
        }

        await db.SaveChangesAsync(ct);
        return stuck.Count;
    }
}

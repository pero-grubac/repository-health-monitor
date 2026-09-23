using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>Runs a full scan: sync repos, fetch, score, save results, reconcile issues.</summary>
public class ScannerService(
    IGitHubClient github,
    IEnumerable<IChecker> checkers,
    ScoreCalculator calculator,
    RepositorySyncService sync,
    RuleService rules,
    IssueTracker issues,
    AppDbContext db,
    TimeProvider clock,
    ILogger<ScannerService> log)
{
    /// <summary>Repositories fetched from GitHub at the same time. Keeps us polite and under abuse limits.</summary>
    private const int FetchConcurrency = 4;

    private sealed record Fetched(Repository Repo, RepositoryData? Data, Exception? Error);

    /// <summary>
    /// Always returns the finished <see cref="ScanRun"/>, failed or not. A single repository failing
    /// is counted and skipped; only a scan-wide problem or all repositories failing marks the run failed.
    /// </summary>
    public async Task<ScanRun> RunAsync(TriggerType trigger, CancellationToken ct = default) =>
        await ExecuteAsync(await BeginAsync(trigger, ct), ct);

    /// <summary>Creates the run record, so a caller can hand out its id before the long scan starts.</summary>
    public async Task<ScanRun> BeginAsync(TriggerType trigger, CancellationToken ct = default)
    {
        var run = new ScanRun { TriggerType = trigger, StartedAt = clock.GetUtcNow() };
        db.ScanRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return run;
    }

    /// <summary>Executes a run created by <see cref="BeginAsync"/> in another scope.</summary>
    public async Task<ScanRun> ExecuteAsync(int runId, CancellationToken ct = default) =>
        await ExecuteAsync(await db.ScanRuns.SingleAsync(r => r.Id == runId, ct), ct);

    public async Task<ScanRun> ExecuteAsync(ScanRun run, CancellationToken ct = default)
    {
        try
        {
            await ScanAllAsync(run, ct);

            if (run.RepositoriesScanned == 0 && run.RepositoriesFailed > 0)
            {
                run.Status = ScanStatus.Failed;
                run.ErrorMessage = $"All {run.RepositoriesFailed} repositories failed to scan";
            }
            else
            {
                run.Status = ScanStatus.Completed;
            }
        }
        catch (OperationCanceledException)
        {
            run.Status = ScanStatus.Failed;
            run.ErrorMessage = "Scan was cancelled";
            run.FinishedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Scan {RunId} failed", run.Id);
            run.Status = ScanStatus.Failed;
            run.ErrorMessage = ex.Message;
        }

        await FinishAsync(run, ct);
        log.LogInformation("Scan {RunId} {Status}: {Scanned} scanned, {Failed} failed",
            run.Id, run.Status, run.RepositoriesScanned, run.RepositoriesFailed);
        return run;
    }

    /// <summary>
    /// Saves the run's final state. If the scan died on a failed save, the context still holds that
    /// broken pending change and would fail again here, leaving the run stuck as Running. In that
    /// case drop the pending changes and save only the run itself.
    /// </summary>
    private async Task FinishAsync(ScanRun run, CancellationToken ct)
    {
        run.FinishedAt = clock.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Could not save scan {RunId} normally, saving only its final state", run.Id);
            db.ChangeTracker.Clear();
            db.Entry(run).State = EntityState.Modified;
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task ScanAllAsync(ScanRun run, CancellationToken ct)
    {
        // One list call serves both the sync and the per-repo fetches.
        var remote = await github.GetRepositoriesAsync(ct);
        await sync.SyncAsync(remote, ct);
        var infos = remote.ToDictionary(r => r.Id);

        var tracked = await db.Repositories.Where(r => r.IsTracked).OrderBy(r => r.Name).ToListAsync(ct);
        var globalRules = await rules.GetGlobalAsync(ct);
        var overrides = await rules.GetOverridesAsync(ct);

        // Network calls run concurrently, database work stays sequential (DbContext is not thread-safe).
        using var gate = new SemaphoreSlim(FetchConcurrency);
        var fetches = tracked
            .Where(r => infos.ContainsKey(r.GitHubId))
            .Select(r => FetchAsync(r, infos[r.GitHubId], gate, ct))
            .ToList();

        foreach (var fetch in fetches)
        {
            var (repo, data, error) = await fetch;
            if (data is null)
            {
                log.LogWarning(error, "Could not fetch {Repo}, keeping its previous score", repo.FullName);
                run.RepositoriesFailed++;
                continue;
            }

            await ScoreAndSaveAsync(run, repo, data, overrides.GetValueOrDefault(repo.Id) ?? globalRules, ct);
            run.RepositoriesScanned++;
        }
    }

    private async Task<Fetched> FetchAsync(Repository repo, GitHubRepoInfo info, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            return new Fetched(repo, await github.GetRepositoryDataAsync(info, ct), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Fetched(repo, null, ex);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ScoreAndSaveAsync(ScanRun run, Repository repo, RepositoryData data, RuleConfig rules, CancellationToken ct)
    {
        var checks = calculator.Evaluate(checkers, data, rules);
        var score = calculator.Calculate(checks);
        var now = clock.GetUtcNow();

        db.ScanResults.Add(new ScanResult
        {
            ScanRunId = run.Id,
            RepositoryId = repo.Id,
            HealthScore = score,
            ScannedAt = now,
            CheckResults = checks.Select(c => new CheckResult
            {
                CheckerKey = c.CheckerKey,
                Code = c.Code,
                Passed = c.Passed,
                Score = c.Score,
                MaxScore = c.MaxScore,
                Severity = c.Severity,
                Message = c.Message,
            }).ToList(),
        });

        repo.LatestScore = score;
        repo.LastScannedAt = now;
        await issues.ReconcileAsync(repo.Id, checks, now, ct);

        // Saved per repository so a crash midway keeps everything scanned so far.
        await db.SaveChangesAsync(ct);
    }
}

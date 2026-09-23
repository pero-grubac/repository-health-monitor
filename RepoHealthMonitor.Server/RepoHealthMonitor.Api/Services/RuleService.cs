using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>
/// Resolves scan rules. There is one global default row; a per-repository row replaces it
/// completely for that repository (no field-by-field merging, so an override is easy to reason about).
/// </summary>
public class RuleService(AppDbContext db)
{
    /// <summary>The global rules, created with defaults the first time they are needed.</summary>
    public async Task<RuleConfig> GetGlobalAsync(CancellationToken ct = default)
    {
        var global = await db.RuleConfigs.FirstOrDefaultAsync(r => r.RepositoryId == null, ct);
        if (global is null)
        {
            global = new RuleConfig();
            db.RuleConfigs.Add(global);
            await db.SaveChangesAsync(ct);
        }
        return global;
    }

    /// <summary>Per-repository overrides keyed by repository id.</summary>
    public async Task<Dictionary<int, RuleConfig>> GetOverridesAsync(CancellationToken ct = default) =>
        await db.RuleConfigs
            .Where(r => r.RepositoryId != null)
            .ToDictionaryAsync(r => r.RepositoryId!.Value, ct);
}

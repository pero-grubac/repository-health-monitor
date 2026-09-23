using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Auth;

/// <summary>Which admin sessions are still allowed. See <see cref="SecurityState"/>.</summary>
public class AdminSessions(AppDbContext db)
{
    /// <summary>The version a new admin session is issued under, and the only one that is accepted.</summary>
    public async Task<int> CurrentVersionAsync(CancellationToken ct = default)
    {
        var version = await db.SecurityState.Select(s => (int?)s.AdminSessionVersion).FirstOrDefaultAsync(ct);
        return version is > 0 ? version.Value : 1;
    }

    /// <summary>Ends every admin session that exists now. A new sign-in is needed afterwards.</summary>
    public async Task EndAllAsync(CancellationToken ct = default)
    {
        var state = await db.SecurityState.FirstOrDefaultAsync(ct);
        if (state is null)
            db.SecurityState.Add(new SecurityState { AdminSessionVersion = 2 });
        else
            state.AdminSessionVersion++;

        await db.SaveChangesAsync(ct);
    }
}

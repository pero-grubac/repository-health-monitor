using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

public enum PasscodeStatus { Active, Expired, Revoked }

/// <summary>Creating, redeeming, listing and revoking friend passcodes.</summary>
public class PasscodeService(AppDbContext db, TimeProvider clock)
{
    public const int MaxLabelLength = 60;
    public const int MaxHours = 24 * 30;

    /// <summary>Creates a passcode. The plaintext code is returned once and never stored.</summary>
    public async Task<(Passcode Passcode, string Code)> CreateAsync(string label, int hours, CancellationToken ct = default)
    {
        var code = PasscodeCodec.Generate();
        var now = clock.GetUtcNow();

        var passcode = new Passcode
        {
            Label = label.Trim(),
            CodeHash = PasscodeCodec.Hash(PasscodeCodec.Normalize(code)!),
            CreatedAt = now,
            ExpiresAt = now.AddHours(hours),
        };
        db.Passcodes.Add(passcode);
        await db.SaveChangesAsync(ct);

        return (passcode, code);
    }

    /// <summary>
    /// The passcode this code opens, or null. Unknown, malformed, expired and revoked codes are
    /// indistinguishable to the caller, so probing reveals nothing.
    /// </summary>
    public async Task<Passcode?> RedeemAsync(string? code, CancellationToken ct = default)
    {
        var normalized = PasscodeCodec.Normalize(code);
        if (normalized is null) return null;

        var hash = PasscodeCodec.Hash(normalized);
        var now = clock.GetUtcNow();

        // A lookup by hash: the database never compares secrets character by character.
        var passcode = await db.Passcodes.FirstOrDefaultAsync(
            p => p.CodeHash == hash && p.RevokedAt == null && p.ExpiresAt > now, ct);
        if (passcode is null) return null;

        passcode.LastUsedAt = now;
        passcode.RedeemCount++;
        await db.SaveChangesAsync(ct);
        return passcode;
    }

    /// <summary>Revokes a passcode. Returns false when it does not exist. Revoking twice is harmless.</summary>
    public async Task<bool> RevokeAsync(int id, CancellationToken ct = default)
    {
        var passcode = await db.Passcodes.FindAsync([id], ct);
        if (passcode is null) return false;

        passcode.RevokedAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<List<Passcode>> ListAsync(CancellationToken ct = default) =>
        (await db.Passcodes.ToListAsync(ct)).OrderByDescending(p => p.CreatedAt).ToList();

    public PasscodeStatus StatusOf(Passcode passcode) =>
        passcode.RevokedAt is not null ? PasscodeStatus.Revoked
        : passcode.ExpiresAt <= clock.GetUtcNow() ? PasscodeStatus.Expired
        : PasscodeStatus.Active;
}

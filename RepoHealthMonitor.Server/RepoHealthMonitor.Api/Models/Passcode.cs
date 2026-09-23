namespace RepoHealthMonitor.Api.Models;

/// <summary>A time-limited friend passcode. Only a hash of the code is stored.</summary>
public class Passcode
{
    public int Id { get; set; }
    public required string Label { get; set; }
    public required string CodeHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public int RedeemCount { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

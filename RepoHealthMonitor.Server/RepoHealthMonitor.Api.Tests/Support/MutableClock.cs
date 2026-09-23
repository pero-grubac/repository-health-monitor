namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>A clock tests can move, so "a week later" needs no waiting.</summary>
public sealed class MutableClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

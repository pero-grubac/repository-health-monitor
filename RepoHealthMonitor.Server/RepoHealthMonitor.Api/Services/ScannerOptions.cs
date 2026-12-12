namespace RepoHealthMonitor.Api.Services;

public class ScannerOptions
{
    public const string Section = "Scanner";

    /// <summary>Master switch for the background scheduler. Manual scans still work when off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Day and hour (UTC) of the weekly scheduled scan.</summary>
    public DayOfWeek WeeklyDay { get; set; } = DayOfWeek.Monday;
    public int WeeklyHourUtc { get; set; } = 8;

    /// <summary>
    /// At startup, scan right away when no scan completed since the last weekly slot, or in the last <see cref="StaleAfterDays"/>
    /// days. Covers a server that was down or asleep at the scheduled time.
    /// </summary>
    public bool CatchUpOnStartup { get; set; } = true;
    public int StaleAfterDays { get; set; } = 7;

    /// <summary>
    /// How often, between scans, GitHub is asked which repositories are still public. This is what takes a repository off the
    /// public pages soon after it is made private (otherwise that waits for the next scan). 0 turns it off.
    /// </summary>
    public int SyncEveryMinutes { get; set; } = 60;
}

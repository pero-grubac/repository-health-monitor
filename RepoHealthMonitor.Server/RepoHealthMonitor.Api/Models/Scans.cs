namespace RepoHealthMonitor.Api.Models;

/// <summary>One execution of a scan across all tracked repositories.</summary>
public class ScanRun
{
    public int Id { get; set; }
    public TriggerType TriggerType { get; set; }
    public ScanStatus Status { get; set; } = ScanStatus.Running;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public int RepositoriesScanned { get; set; }

    /// <summary>Repositories that could not be fetched (rate limit, network). Their previous score is kept.</summary>
    public int RepositoriesFailed { get; set; }
    public string? ErrorMessage { get; set; }

    public List<ScanResult> Results { get; set; } = [];
}

/// <summary>The outcome of scanning a single repository within a <see cref="ScanRun"/>.</summary>
public class ScanResult
{
    public int Id { get; set; }
    public int ScanRunId { get; set; }
    public ScanRun ScanRun { get; set; } = null!;
    public int RepositoryId { get; set; }
    public Repository Repository { get; set; } = null!;
    public int HealthScore { get; set; }
    public DateTimeOffset ScannedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<CheckResult> CheckResults { get; set; } = [];
}

/// <summary>The outcome of one checker for one <see cref="ScanResult"/>.</summary>
public class CheckResult
{
    public int Id { get; set; }
    public int ScanResultId { get; set; }
    public ScanResult ScanResult { get; set; } = null!;

    public required string CheckerKey { get; set; }

    /// <summary>Stable machine-readable outcome, e.g. <c>readme.too_short</c>. Issues are keyed on it.</summary>
    public required string Code { get; set; }
    public bool Passed { get; set; }
    public int Score { get; set; }
    public int MaxScore { get; set; }
    public Severity Severity { get; set; }
    public required string Message { get; set; }
}

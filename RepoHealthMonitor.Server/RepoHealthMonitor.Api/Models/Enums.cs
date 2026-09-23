using System.Text.Json.Serialization;

namespace RepoHealthMonitor.Api.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Severity { Info, Warning, Critical }

public enum TriggerType { Scheduled, Manual }

public enum ScanStatus { Running, Completed, Failed }

/// <summary>Derived from the health score, see <c>ScoreCalculator.StatusFor</c>.</summary>
public enum HealthStatus { Passing, Warning, Critical }

/// <summary>Who may see a repository. One choice instead of two flags, so no contradictory state can be stored.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Audience { Hidden, Friends, Public }

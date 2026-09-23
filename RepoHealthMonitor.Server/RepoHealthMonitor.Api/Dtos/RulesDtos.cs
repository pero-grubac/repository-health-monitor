using System.ComponentModel.DataAnnotations;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Dtos;

/// <summary>How one check is switched, weighted and rated. Null weight or severity means "the checker's default".</summary>
public record CheckSettingDto
{
    public bool Enabled { get; init; } = true;

    /// <summary>Points the check is worth. Scores are normalized to 0..100, so only the ratio between checks matters.</summary>
    [Range(1, 100)]
    public int? MaxScore { get; init; }

    [EnumDataType(typeof(Severity))]
    public Severity? Severity { get; init; }
}

/// <summary>A complete set of scan rules. Used for the global rules and for a repository's own override.</summary>
public record RuleSetDto
{
    /// <summary>Shortest README that still counts as documentation. 0 switches the length check off.</summary>
    [Range(0, 20000)]
    public int MinReadmeLength { get; init; }

    /// <summary>A repository with no commit for this many days counts as inactive.</summary>
    [Range(1, 3650)]
    public int InactiveAfterDays { get; init; }

    [Required]
    public List<string> RequiredReadmeSections { get; init; } = [];

    /// <summary>Per-check settings by check key. A check that is not listed keeps its defaults.</summary>
    [Required]
    public Dictionary<string, CheckSettingDto> Checks { get; init; } = [];
}

public record RuleOverrideDto(int RepositoryId, string RepositoryName);

public record RulesResponse(
    RuleSetDto Rules,
    /// <summary>The section keys a README can be required to have.</summary>
    IReadOnlyList<string> AvailableSections,
    /// <summary>Repositories that have their own rules instead of the global ones.</summary>
    IReadOnlyList<RuleOverrideDto> Overrides);

public record RepoRulesResponse(
    /// <summary>True when the repository has its own rules, false when it follows the global ones.</summary>
    bool IsCustom,
    /// <summary>What the next scan will use for this repository.</summary>
    RuleSetDto Rules,
    RuleSetDto GlobalRules);

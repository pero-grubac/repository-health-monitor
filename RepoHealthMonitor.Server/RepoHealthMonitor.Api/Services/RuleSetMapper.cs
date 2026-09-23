using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Dtos;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>Translates between the stored <see cref="RuleConfig"/> and the API's <see cref="RuleSetDto"/>, and validates edits.</summary>
public static class RuleSetMapper
{
    /// <summary>The README sections a rule can require.</summary>
    public static IReadOnlyList<string> AvailableSections { get; } = [.. ReadmeChecker.SectionKeywords.Keys];

    public static RuleSetDto ToDto(RuleConfig config) => new()
    {
        MinReadmeLength = config.MinReadmeLength,
        InactiveAfterDays = config.InactiveAfterDays,
        RequiredReadmeSections = [.. config.RequiredReadmeSections],
        Checks = config.Checks.ToDictionary(
            kv => kv.Key,
            kv => new CheckSettingDto { Enabled = kv.Value.Enabled, MaxScore = kv.Value.MaxScore, Severity = kv.Value.Severity }),
    };

    /// <summary>
    /// Problems with an edit, keyed by the field they belong to. Empty means valid. Range checks on single
    /// fields are done by the framework; this covers what depends on other data.
    /// </summary>
    public static Dictionary<string, string[]> Validate(RuleSetDto rules, IEnumerable<IChecker> checkers)
    {
        var errors = new Dictionary<string, string[]>();
        var known = checkers.ToList();

        var unknownSections = rules.RequiredReadmeSections.Where(s => !AvailableSections.Contains(s)).Distinct().ToList();
        if (unknownSections.Count > 0)
            errors[nameof(RuleSetDto.RequiredReadmeSections)] =
                [$"Unknown section(s): {string.Join(", ", unknownSections)}. Choose from: {string.Join(", ", AvailableSections)}."];
        else if (rules.RequiredReadmeSections.Distinct().Count() != rules.RequiredReadmeSections.Count)
            errors[nameof(RuleSetDto.RequiredReadmeSections)] = ["Each section can be listed only once."];

        // The enum parser accepts "Warning,Info" and turns it into the number 3, which is no severity at all.
        // The framework's own check does not reach values nested inside the dictionary, so it is done here.
        var badSeverity = rules.Checks.Where(kv => kv.Value.Severity is { } s && !Enum.IsDefined(s)).Select(kv => kv.Key).ToList();
        if (badSeverity.Count > 0)
            AddError(errors, nameof(RuleSetDto.Checks), $"Not a valid severity for: {string.Join(", ", badSeverity)}. Use Info, Warning or Critical.");

        var knownKeys = known.Select(c => c.Key).ToHashSet();
        var unknownChecks = rules.Checks.Keys.Where(k => !knownKeys.Contains(k)).ToList();
        if (unknownChecks.Count > 0)
            AddError(errors, nameof(RuleSetDto.Checks), $"Unknown check(s): {string.Join(", ", unknownChecks)}.");
        else if (!known.Any(c => !rules.Checks.TryGetValue(c.Key, out var s) || s.Enabled))
            // With every check off there is nothing to score, and every repository would show 0.
            AddError(errors, nameof(RuleSetDto.Checks), "At least one check must stay enabled.");

        return errors;
    }

    private static void AddError(Dictionary<string, string[]> errors, string field, string message) =>
        errors[field] = errors.TryGetValue(field, out var existing) ? [.. existing, message] : [message];

    /// <summary>
    /// Copies an edit onto <paramref name="target"/>. Settings equal to the checker's own defaults are not stored,
    /// so "default" stays a single state and the stored rules only list what was actually changed.
    /// </summary>
    public static void Apply(RuleSetDto rules, RuleConfig target, IEnumerable<IChecker> checkers)
    {
        target.MinReadmeLength = rules.MinReadmeLength;
        target.InactiveAfterDays = rules.InactiveAfterDays;
        target.RequiredReadmeSections = [.. rules.RequiredReadmeSections];

        var checks = new Dictionary<string, CheckSetting>();
        foreach (var checker in checkers)
        {
            if (!rules.Checks.TryGetValue(checker.Key, out var setting))
                continue;

            var stored = new CheckSetting
            {
                Enabled = setting.Enabled,
                MaxScore = setting.MaxScore == checker.Defaults.MaxScore ? null : setting.MaxScore,
                Severity = setting.Severity == checker.Defaults.Severity ? null : setting.Severity,
            };

            if (stored is { Enabled: true, MaxScore: null, Severity: null })
                continue;
            checks[checker.Key] = stored;
        }
        target.Checks = checks;
    }
}

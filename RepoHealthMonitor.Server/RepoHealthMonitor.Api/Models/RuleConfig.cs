namespace RepoHealthMonitor.Api.Models;

/// <summary>
/// Scan rules. The row with a null <see cref="RepositoryId"/> is the global default;
/// a row with a repository id overrides it for that repository.
/// </summary>
public class RuleConfig
{
    public int Id { get; set; }
    public int? RepositoryId { get; set; }

    public int MinReadmeLength { get; set; } = 200;
    public int InactiveAfterDays { get; set; } = 180;

    /// <summary>
    /// Section keys a README must contain, see <c>ReadmeChecker.SectionKeywords</c>.
    /// "license" is deliberately not required by default: the LICENSE check already covers it,
    /// and hardly any README has a License section, so requiring it would cost every repo twice.
    /// </summary>
    public List<string> RequiredReadmeSections { get; set; } = ["description", "installation", "usage"];

    /// <summary>Per-checker overrides keyed by <c>IChecker.Key</c>. A missing key means defaults.</summary>
    public Dictionary<string, CheckSetting> Checks { get; set; } = [];

    public CheckSetting SettingFor(string checkerKey) =>
        Checks.TryGetValue(checkerKey, out var setting) ? setting : new CheckSetting();
}

public class CheckSetting
{
    public bool Enabled { get; set; } = true;
    public int? MaxScore { get; set; }
    public Severity? Severity { get; set; }
}

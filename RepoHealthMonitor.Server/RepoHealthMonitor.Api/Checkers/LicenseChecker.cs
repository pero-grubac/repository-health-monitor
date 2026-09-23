using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Checkers;

/// <summary>Relies on GitHub's own license detection instead of parsing license text.</summary>
public class LicenseChecker : IChecker
{
    public string Key => "license";
    public string Name => "LICENSE";
    public CheckDefaults Defaults => new(15, Severity.Critical);

    public CheckOutcome Check(RepositoryData repo, RuleConfig rules) => repo.LicenseSpdxId switch
    {
        null or "" => new CheckOutcome(0, "license.missing", "No LICENSE file found"),
        "NOASSERTION" or "OTHER" => new CheckOutcome(0.5, "license.unrecognized",
            "LICENSE file exists but is not a recognized license"),
        var id => new CheckOutcome(1, "license.ok", $"Licensed under {id}"),
    };
}

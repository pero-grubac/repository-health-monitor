namespace RepoHealthMonitor.Api;

/// <summary>
/// Settings a deployed API cannot do without. Checked at start-up in Production, so a missing one fails the deploy with a
/// plain message (and the host keeps the previous version running) instead of failing the first request.
/// The signing secret is not here: <c>AuthOptions</c> validation already refuses to start without it.
/// </summary>
public static class ProductionSettings
{
    /// <summary>Everything wrong with the configuration, empty when it is fine.</summary>
    public static IReadOnlyList<string> Problems(IConfiguration config)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(config.GetConnectionString("Default")))
            problems.Add("ConnectionStrings:Default must be set (environment variable ConnectionStrings__Default)");

        // "*" accepts any Host header. A pattern such as "*.onrender.com" is a deliberate choice and is allowed.
        var hosts = config["AllowedHosts"];
        if (string.IsNullOrWhiteSpace(hosts) || hosts.Split(';').Any(h => h.Trim() == "*"))
            problems.Add("AllowedHosts must name the API's own host name, not \"*\" (environment variable AllowedHosts, " +
                "for example repohealth-api.onrender.com)");

        return problems;
    }

    /// <exception cref="InvalidOperationException">One or more settings are missing. The message names all of them.</exception>
    public static void EnsureValid(IConfiguration config)
    {
        var problems = Problems(config);
        if (problems.Count > 0)
            throw new InvalidOperationException("The API cannot start in Production: " + string.Join("; ", problems));
    }
}

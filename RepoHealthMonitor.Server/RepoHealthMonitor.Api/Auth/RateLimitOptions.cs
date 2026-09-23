namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// Ceilings for the endpoints anyone on the internet can call, on top of the per-address limits. The per-address limit depends
/// on knowing the caller's real address, which depends on how the API is deployed behind proxies; these totals do not, so a caller
/// who hides or changes their address still cannot make more than this many attempts a minute between them.
/// </summary>
public class RateLimitOptions
{
    public const string Section = "RateLimits";

    /// <summary>All passcode attempts from everybody together. One person gets 5 a minute; this is the total for the site.</summary>
    public int PasscodeAttemptsPerMinute { get; set; } = 60;

    /// <summary>All sign-in redirects and callbacks together.</summary>
    public int SignInRequestsPerMinute { get; set; } = 120;

    /// <summary>Requests to the public pages from one address. Generous: a busy office shares an address.</summary>
    public int PublicRequestsPerAddressPerMinute { get; set; } = 300;
}

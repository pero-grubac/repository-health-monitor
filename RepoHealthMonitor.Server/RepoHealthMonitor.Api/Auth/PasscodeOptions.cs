namespace RepoHealthMonitor.Api.Auth;

public class PasscodeOptions
{
    public const string Section = "Passcodes";

    /// <summary>Redeem attempts allowed per client per window. Successful attempts count too.</summary>
    public int RedeemPermitLimit { get; set; } = 5;
    public int RedeemWindowSeconds { get; set; } = 60;
}

public static class RateLimitPolicies
{
    public const string PasscodeRedeem = "passcode-redeem";

    /// <summary>The GitHub sign-in endpoints. Generous, since the point is only to stop hammering.</summary>
    public const string OAuth = "oauth";
}

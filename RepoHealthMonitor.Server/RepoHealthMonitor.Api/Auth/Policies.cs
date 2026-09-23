namespace RepoHealthMonitor.Api.Auth;

public static class Roles
{
    public const string Friend = "friend";
    public const string Admin = "admin";
}

/// <summary>Authorization policy names. Guests are simply unauthenticated requests.</summary>
public static class Policies
{
    /// <summary>A friend or the admin.</summary>
    public const string Friend = "Friend";

    /// <summary>The admin only.</summary>
    public const string Admin = "Admin";
}

/// <summary>Claim names used in session tokens. Short names, and inbound claim mapping is switched off.</summary>
public static class SessionClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";

    /// <summary>The passcode a friend session was created from, checked on every request.</summary>
    public const string PasscodeId = "pid";

    /// <summary>The admin session version the token was issued under. Signing out raises the current one.</summary>
    public const string SessionVersion = "ver";
}

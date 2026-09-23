namespace RepoHealthMonitor.Api.Auth;

public class AuthOptions
{
    public const string Section = "Auth";
    public const int MinSecretLength = 32;

    /// <summary>
    /// A signing secret that a person could have typed is guessable offline: anyone with a session cookie (a friend has one)
    /// can try guesses against its signature. So besides being long, the secret must not be repetitive. A random one
    /// (<c>openssl rand -base64 48</c>) has 40 or more different characters.
    /// </summary>
    public const int MinDistinctSecretCharacters = 12;

    public static bool IsStrongSecret(string secret) =>
        secret.Length >= MinSecretLength && secret.Distinct().Count() >= MinDistinctSecretCharacters;

    public JwtSettings Jwt { get; set; } = new();
    public GitHubLoginSettings GitHub { get; set; } = new();

    /// <summary>How long an admin session lasts. Friend sessions last as long as their passcode.</summary>
    public int AdminSessionHours { get; set; } = 8;

    public string CookieName { get; set; } = "rh_session";
}

/// <summary>The GitHub OAuth App that signs the admin in, and the one account allowed to be admin.</summary>
public class GitHubLoginSettings
{
    /// <summary>From github.com/settings/developers. Not secret.</summary>
    public string ClientId { get; set; } = "";

    /// <summary>Secret. Set with <c>dotnet user-secrets</c> locally, or <c>Auth__GitHub__ClientSecret</c> when deployed.</summary>
    public string ClientSecret { get; set; } = "";

    /// <summary>
    /// The numeric GitHub user id of the admin. An id, not a login: logins can be renamed and re-registered
    /// by someone else, ids cannot. It is public information, so it can live in appsettings.json.
    /// </summary>
    public long AllowedUserId { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret) && AllowedUserId > 0;
}

public class JwtSettings
{
    /// <summary>
    /// HMAC signing key, at least 32 characters. Set <c>Auth__Jwt__Secret</c> when deployed.
    /// In Development a random key is generated at startup, so sessions reset on restart and no secret is committed.
    /// </summary>
    public string Secret { get; set; } = "";
    public string Issuer { get; set; } = "repohealth-api";
    public string Audience { get; set; } = "repohealth-web";
}

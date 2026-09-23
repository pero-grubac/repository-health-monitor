using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace RepoHealthMonitor.Api.Auth;

public record IssuedToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Creates signed session tokens. Validation is done by the JWT bearer handler, see <c>AuthExtensions</c>.</summary>
public class TokenService
{
    private readonly AuthOptions _options;
    private readonly TimeProvider _clock;
    private readonly SigningCredentials _credentials;
    private readonly JsonWebTokenHandler _handler = new();

    public TokenService(IOptions<AuthOptions> options, TimeProvider clock)
    {
        _options = options.Value;
        _clock = clock;
        _credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Jwt.Secret)),
            SecurityAlgorithms.HmacSha256);
    }

    /// <param name="gitHubUserId">The numeric GitHub id. Logins can be renamed and reassigned, ids cannot.</param>
    /// <param name="sessionVersion">The current <see cref="AdminSessions"/> version. A token from before the last sign-out is refused.</param>
    public IssuedToken IssueAdmin(long gitHubUserId, string login, int sessionVersion = 1) =>
        Issue(Roles.Admin, gitHubUserId.ToString(), login, passcodeId: null,
            _clock.GetUtcNow().AddHours(_options.AdminSessionHours), sessionVersion);

    /// <summary>A friend session ends when the passcode it came from expires, and dies earlier if that passcode is revoked.</summary>
    public IssuedToken IssueFriend(int passcodeId, string label, DateTimeOffset passcodeExpiresAt) =>
        Issue(Roles.Friend, $"passcode:{passcodeId}", label, passcodeId, passcodeExpiresAt);

    private IssuedToken Issue(string role, string subject, string name, int? passcodeId, DateTimeOffset expiresAt, int? sessionVersion = null)
    {
        var now = _clock.GetUtcNow();
        var claims = new Dictionary<string, object>
        {
            [SessionClaims.Subject] = subject,
            [SessionClaims.Name] = name,
            [SessionClaims.Role] = role,
        };
        if (passcodeId is not null)
            claims[SessionClaims.PasscodeId] = passcodeId.Value.ToString();
        if (sessionVersion is not null)
            claims[SessionClaims.SessionVersion] = sessionVersion.Value.ToString();

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Jwt.Issuer,
            Audience = _options.Jwt.Audience,
            Claims = claims,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _credentials,
        });

        return new IssuedToken(token, expiresAt);
    }
}

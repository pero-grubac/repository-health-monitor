using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RepoHealthMonitor.Api.Data;

namespace RepoHealthMonitor.Api.Auth;

public static class AuthExtensions
{
    public static IServiceCollection AddSessionAuthentication(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<AuthOptions>()
            .Bind(config.GetSection(AuthOptions.Section))
            .Validate(o => o.Jwt.Secret.Length >= AuthOptions.MinSecretLength,
                $"Auth:Jwt:Secret must be set to at least {AuthOptions.MinSecretLength} characters " +
                "(environment variable Auth__Jwt__Secret)")
            .Validate(o => o.Jwt.Secret.Length < AuthOptions.MinSecretLength || AuthOptions.IsStrongSecret(o.Jwt.Secret),
                "Auth:Jwt:Secret is too repetitive to be safe: it must be random. Generate one with: openssl rand -base64 48")
            .Validate(o => o.AdminSessionHours is > 0 and <= 24 * 30, "Auth:AdminSessionHours must be between 1 and 720")
            .ValidateOnStart();

        // No secret committed anywhere: in Development, make one up. Sessions then reset on every restart.
        services.AddOptions<AuthOptions>().PostConfigure<IHostEnvironment>((o, environment) =>
        {
            if (string.IsNullOrWhiteSpace(o.Jwt.Secret) && environment.IsDevelopment())
                o.Jwt.Secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        });

        services.AddSingleton<TokenService>();
        services.AddScoped<AdminSessions>();
        services.AddSingleton<SessionCookie>();
        services.AddSingleton<OAuthCookie>();
        services.AddSingleton<OAuthStateProtector>();
        services.AddHttpClient<IGitHubOAuthClient, GitHubOAuthClient>(http =>
        {
            http.Timeout = TimeSpan.FromSeconds(10);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RepoHealthMonitor"); // GitHub rejects requests without one
        });

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>, TimeProvider>(ConfigureJwtBearer);

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Friend, p => p.RequireRole(Roles.Friend, Roles.Admin))
            .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin))
            // Fail closed. A route that says nothing about who may call it (a new controller, a forgotten attribute) requires a
            // signed-in user, instead of being open to the world. Public routes have to say [AllowAnonymous] out loud.
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }

    /// <summary>
    /// An admin token is only as good as the server says it is now: it must be the one account allowed to be admin (so removing
    /// someone from the allow-list takes effect at once), and it must have been issued under the current session version, so
    /// signing out ends every session, including a stolen one.
    /// </summary>
    private static async Task ValidateAdminSessionAsync(TokenValidatedContext context, AuthOptions auth)
    {
        var principal = context.Principal!;

        var allowed = auth.GitHub.AllowedUserId > 0 && principal.FindFirstValue(SessionClaims.Subject) == auth.GitHub.AllowedUserId.ToString();
        if (!allowed)
        {
            context.Fail("This account is not the admin");
            return;
        }

        var sessions = context.HttpContext.RequestServices.GetRequiredService<AdminSessions>();
        // Not tied to the request: the bearer handler logs a cancelled check as an error, and the query takes a millisecond.
        var current = await sessions.CurrentVersionAsync(CancellationToken.None);
        var issuedUnder = int.TryParse(principal.FindFirstValue(SessionClaims.SessionVersion), out var version) ? version : 0;

        if (issuedUnder != current)
            context.Fail("This session was ended");
    }

    private static void ConfigureJwtBearer(JwtBearerOptions o, IOptions<AuthOptions> authOptions, TimeProvider clock)
    {
        var auth = authOptions.Value;

        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = auth.Jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = auth.Jwt.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(auth.Jwt.Secret)),
            // Only what we issue: blocks "alg: none" and algorithm-confusion tricks.
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            // Uses the injected clock (not the machine's) so expiry can be tested, with a small allowance for drift.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var skew = TimeSpan.FromSeconds(30);
                return expires is not null && expires.Value + skew > now
                       && (notBefore is null || notBefore.Value - skew <= now);
            },
            NameClaimType = SessionClaims.Name,
            RoleClaimType = SessionClaims.Role,
        };

        o.Events = new JwtBearerEvents
        {
            // The token comes from the httpOnly cookie and nowhere else. An Authorization header is ignored,
            // so a leaked token pasted into a URL or header has no special power.
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue(auth.CookieName, out var token) && !string.IsNullOrEmpty(token))
                    context.Token = token;
                else
                    context.NoResult();
                return Task.CompletedTask;
            },

            // A JWT is valid until it expires, but a friend passcode can be revoked. Check it on every request
            // so revoking takes effect immediately instead of when the session would have ended.
            OnTokenValidated = async context =>
            {
                var principal = context.Principal!;

                if (principal.IsInRole(Roles.Admin))
                {
                    await ValidateAdminSessionAsync(context, auth);
                    return;
                }

                if (!principal.IsInRole(Roles.Friend))
                    return;

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                var claim = principal.FindFirstValue(SessionClaims.PasscodeId);

                var active = int.TryParse(claim, out var passcodeId) &&
                             await db.Passcodes.AnyAsync(
                                 p => p.Id == passcodeId && p.RevokedAt == null && p.ExpiresAt > now,
                                 CancellationToken.None); // not tied to the request, see ValidateAdminSessionAsync

                if (!active)
                    context.Fail("The passcode is no longer valid");
            },
        };
    }
}

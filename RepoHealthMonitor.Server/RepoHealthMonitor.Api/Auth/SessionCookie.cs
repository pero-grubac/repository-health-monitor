using Microsoft.Extensions.Options;

namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// The one place that knows how the session cookie is set. It is httpOnly (scripts cannot read it),
/// SameSite=Strict (never sent on cross-site requests) and Secure everywhere except local development.
/// </summary>
public class SessionCookie(IOptions<AuthOptions> options, IHostEnvironment environment)
{
    public string Name => options.Value.CookieName;

    public void Set(HttpResponse response, IssuedToken token) =>
        response.Cookies.Append(Name, token.Token, Attributes(token.ExpiresAt));

    public void Clear(HttpResponse response) => response.Cookies.Delete(Name, Attributes(expires: null));

    private CookieOptions Attributes(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = !environment.IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        Path = "/",
        Expires = expires,
        IsEssential = true,
    };
}

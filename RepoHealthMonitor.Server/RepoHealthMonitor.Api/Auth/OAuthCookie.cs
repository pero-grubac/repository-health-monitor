namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// The cookie that carries a login attempt while the browser is on GitHub. Unlike the session cookie it is
/// SameSite=Lax, because coming back from github.com is a cross-site navigation and a Strict cookie would not
/// be sent. It is limited to the OAuth paths, lives ten minutes, and is deleted the moment the callback runs.
/// </summary>
public class OAuthCookie(IHostEnvironment environment)
{
    public const string Name = "rh_oauth";
    public const string Path = "/api/auth/github";

    public void Set(HttpResponse response, string protectedAttempt) =>
        response.Cookies.Append(Name, protectedAttempt, Attributes(includeMaxAge: true));

    public void Clear(HttpResponse response) => response.Cookies.Delete(Name, Attributes(includeMaxAge: false));

    private CookieOptions Attributes(bool includeMaxAge) => new()
    {
        HttpOnly = true,
        Secure = !environment.IsDevelopment(),
        SameSite = SameSiteMode.Lax,
        Path = Path,
        MaxAge = includeMaxAge ? OAuthStateProtector.Lifetime : null,
        IsEssential = true,
    };
}

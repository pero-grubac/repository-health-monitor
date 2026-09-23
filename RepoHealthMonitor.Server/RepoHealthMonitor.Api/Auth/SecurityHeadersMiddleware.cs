namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// Adds the response headers that tell a browser to be strict with what this API sends. The API only ever returns JSON or a CSV
/// download, never a page, so the policy can be as tight as it gets: nothing may be loaded, framed, sniffed or sent onwards.
/// They are added as the response starts, so error responses carry them too.
/// </summary>
public class SecurityHeadersMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;

            // A JSON response is never to be guessed into HTML or a script.
            headers["X-Content-Type-Options"] = "nosniff";

            // No page, no scripts, no frames, nothing to load: if a response were ever rendered, it could do nothing.
            headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            headers["X-Frame-Options"] = "DENY"; // the same rule for browsers that do not read the policy above

            // The address of a page (which can carry a repository name) is not passed on to other sites.
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=(), interest-cohort=()";

            // Only this site's own pages may read these responses. The web app and the API share an origin.
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // Once a browser has seen this site over HTTPS it will not use plain HTTP for it again. (Behind a proxy that
            // ends TLS, the forwarded scheme makes IsHttps true.)
            if (context.Request.IsHttps)
                headers["Strict-Transport-Security"] = "max-age=63072000; includeSubDomains";

            return Task.CompletedTask;
        });

        await next(context);
    }
}

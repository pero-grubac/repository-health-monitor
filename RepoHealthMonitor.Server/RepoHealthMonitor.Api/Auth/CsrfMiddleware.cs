namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// Cross-site request forgery protection for cookie sessions. Every state-changing /api request must carry
/// an X-Requested-With header. A web page on another site cannot add a custom header without a CORS
/// preflight, and this API allows none, so forged form posts and fetches are rejected.
/// (The session cookie is also SameSite=Strict, which is the first line of defence.)
/// </summary>
public class CsrfMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Requested-With";

    private static readonly HashSet<string> SafeMethods =
        new(["GET", "HEAD", "OPTIONS", "TRACE"], StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context)
    {
        var needsCheck = context.Request.Path.StartsWithSegments("/api")
                         && !SafeMethods.Contains(context.Request.Method)
                         && string.IsNullOrWhiteSpace(context.Request.Headers[HeaderName]);

        if (needsCheck)
        {
            await Results.Problem(
                title: "Forbidden",
                detail: $"State-changing requests must include the {HeaderName} header.",
                statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
            return;
        }

        await next(context);
    }
}

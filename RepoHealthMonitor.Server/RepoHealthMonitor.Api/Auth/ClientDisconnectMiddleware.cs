namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// A visitor who leaves a page mid-request cancels the database work behind it. That is not a server error, so it is answered
/// with 499 (nobody is left to read it) and the request log records it as information instead of a 500 with a stack trace.
/// Sits inside the request logging, so the log sees the 499.
/// </summary>
public class ClientDisconnectMiddleware(RequestDelegate next)
{
    public const int ClientClosedRequest = 499;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested && !context.Response.HasStarted)
        {
            context.Response.StatusCode = ClientClosedRequest;
        }
    }
}

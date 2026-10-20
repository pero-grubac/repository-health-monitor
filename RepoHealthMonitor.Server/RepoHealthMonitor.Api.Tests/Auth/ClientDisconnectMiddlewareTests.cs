using Microsoft.AspNetCore.Http;
using RepoHealthMonitor.Api.Auth;

namespace RepoHealthMonitor.Api.Tests.Auth;

public class ClientDisconnectMiddlewareTests
{
    private static DefaultHttpContext Context(bool aborted)
    {
        var abort = new CancellationTokenSource();
        if (aborted) abort.Cancel();
        return new DefaultHttpContext { RequestAborted = abort.Token };
    }

    [Fact]
    public async Task Work_cancelled_because_the_visitor_left_is_answered_499_instead_of_failing()
    {
        var context = Context(aborted: true);
        var middleware = new ClientDisconnectMiddleware(_ => throw new OperationCanceledException());

        await middleware.InvokeAsync(context);

        Assert.Equal(ClientDisconnectMiddleware.ClientClosedRequest, context.Response.StatusCode);
    }

    [Fact]
    public async Task A_cancellation_while_the_visitor_is_still_there_is_a_real_error_and_is_not_hidden()
    {
        var middleware = new ClientDisconnectMiddleware(_ => throw new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() => middleware.InvokeAsync(Context(aborted: false)));
    }

    [Fact]
    public async Task Other_errors_pass_through_even_when_the_visitor_left()
    {
        var middleware = new ClientDisconnectMiddleware(_ => throw new InvalidOperationException());

        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(Context(aborted: true)));
    }

    [Fact]
    public async Task A_normal_request_is_untouched()
    {
        var context = Context(aborted: false);
        var middleware = new ClientDisconnectMiddleware(c =>
        {
            c.Response.StatusCode = 204;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);

        Assert.Equal(204, context.Response.StatusCode);
    }
}

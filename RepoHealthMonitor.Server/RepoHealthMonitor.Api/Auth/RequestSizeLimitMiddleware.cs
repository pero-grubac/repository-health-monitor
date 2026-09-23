
namespace RepoHealthMonitor.Api.Auth;

/// <summary>
/// Caps how much a request may send. Without a cap, anyone can make the server read a huge body. Requests from people who are not
/// signed in (a passcode attempt, a sign-in redirect) never need more than a few hundred bytes; the admin's own requests carry
/// the text of a README or an issue, so they get more. The size is checked from the declared length first, and again as the
/// body is read, because a request need not declare its length.
/// </summary>
public class RequestSizeLimitMiddleware(RequestDelegate next)
{
    /// <summary>Anything that is not an admin request: a passcode, a sign-out, a sign-in redirect.</summary>
    public const long AnonymousLimit = 16 * 1024;

    /// <summary>Admin requests: a few files of a suggested fix, or the text of an issue or pull request.</summary>
    public const long AdminLimit = 4 * 1024 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        var limit = context.Request.Path.StartsWithSegments("/api/admin") ? AdminLimit : AnonymousLimit;

        if (context.Request.ContentLength > limit)
        {
            await TooLarge(context);
            return;
        }

        context.Request.Body = new LimitedStream(context.Request.Body, limit);
        try
        {
            await next(context);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge && !context.Response.HasStarted)
        {
            await TooLarge(context);
        }
    }

    private static Task TooLarge(HttpContext context) =>
        Results.Problem(
            title: "Request too large",
            detail: "That request is larger than this endpoint accepts.",
            statusCode: StatusCodes.Status413PayloadTooLarge).ExecuteAsync(context);

    /// <summary>Passes the body through, and fails the moment more than the limit has been read.</summary>
    private sealed class LimitedStream(Stream inner, long limit) : Stream
    {
        private long _read;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var count = await inner.ReadAsync(buffer, ct);
            Count(count);
            return count;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            var read = await inner.ReadAsync(buffer.AsMemory(offset, count), ct);
            Count(read);
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            Count(read);
            return read;
        }

        private void Count(int bytes)
        {
            _read += bytes;
            if (_read > limit)
                throw new BadHttpRequestException("The request body is too large.", StatusCodes.Status413PayloadTooLarge);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

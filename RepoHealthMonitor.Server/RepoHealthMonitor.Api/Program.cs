using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using RepoHealthMonitor.Api;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.Fixes;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Services;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsProduction())
    ProductionSettings.EnsureValid(builder.Configuration);

// The web server itself: no "Server: Kestrel" banner, and hard limits on headers and body size (the request body limit is
// enforced per route by RequestSizeLimitMiddleware; this is the backstop for everything else).
builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = RequestSizeLimitMiddleware.AdminLimit;
    o.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
    o.Limits.MaxRequestLineSize = 8 * 1024;
});

builder.Host.UseSerilog((ctx, log) => log
    .ReadFrom.Configuration(ctx.Configuration)
    .WriteTo.Console());

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    // A body the framework cannot read must not be answered with the framework's own wording (internal type names, positions).
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = PublicErrors.InvalidModelState);
// Npgsql tries Kerberos (GSS) encryption first. The production image has no Kerberos library, so that attempt logs an error on
// every start before falling back. Neither Neon nor the local database uses Kerberos, so never try it.
var connection = new NpgsqlConnectionStringBuilder(builder.Configuration.GetConnectionString("Default"))
{
    GssEncryptionMode = GssEncryptionMode.Disable,
};
builder.Services.AddDbContext<AppDbContext>(opt => opt.UseNpgsql(connection.ConnectionString));

// Errors, including 401 and 403, become application/problem+json instead of HTML or empty bodies.
builder.Services.AddProblemDetails();

// Behind Render's or Vercel's proxy the real scheme and client address arrive in X-Forwarded-* headers.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();

    // How many proxies sit in front of the API. The client address is read that many hops from the right of
    // X-Forwarded-For, so a client cannot spoof it by sending its own header. Render alone: 1.
    // Vercel rewriting to Render: 2. It matters because the passcode rate limit is per client address.
    o.ForwardLimit = builder.Configuration.GetValue("Proxy:ForwardLimit", 1);
});

builder.Services.AddSessionAuthentication(builder.Configuration);

var passcodeOptions = builder.Configuration.GetSection(PasscodeOptions.Section).Get<PasscodeOptions>() ?? new();
var rateLimits = builder.Configuration.GetSection(RateLimitOptions.Section).Get<RateLimitOptions>() ?? new();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Totals for the endpoints anyone can call, which hold whatever address the caller appears to have (see RateLimitOptions).
    // They apply IN ADDITION to the per-address policies below.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
    {
        var path = http.Request.Path;

        if (path.StartsWithSegments("/api/friend/session"))
            return RateLimitPartition.GetFixedWindowLimiter("all-passcode-attempts", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = rateLimits.PasscodeAttemptsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

        if (path.StartsWithSegments("/api/auth/github"))
            return RateLimitPartition.GetFixedWindowLimiter("all-sign-in", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = rateLimits.SignInRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

        if (path.StartsWithSegments("/api/public"))
            return RateLimitPartition.GetFixedWindowLimiter("public:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"), _ => new FixedWindowRateLimiterOptions
                { PermitLimit = rateLimits.PublicRequestsPerAddressPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

        return RateLimitPartition.GetNoLimiter("none");
    });

    // Guessing protection for passcodes. Per client address, and successful attempts count too.
    o.AddPolicy(RateLimitPolicies.PasscodeRedeem, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = passcodeOptions.RedeemPermitLimit,
            Window = TimeSpan.FromSeconds(passcodeOptions.RedeemWindowSeconds),
            QueueLimit = 0,
        }));

    o.AddPolicy(RateLimitPolicies.OAuth, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    o.OnRejected = async (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

        await Results.Problem(
            title: "Too many attempts",
            detail: "Please wait a moment before trying again.",
            statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
    };
});

builder.Services.AddOptions<GitHubOptions>()
    .Bind(builder.Configuration.GetSection(GitHubOptions.Section))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Username), "GitHub:Username must be set")
    .Validate(o => !o.IncludePrivate || !string.IsNullOrWhiteSpace(o.Token), "GitHub:IncludePrivate needs GitHub:Token: private repositories cannot be read without one")
    .ValidateOnStart();
builder.Services.AddSingleton<IGitHubClient, OctokitGitHubClient>();
builder.Services.AddSingleton<IGitHubIssueWriter, OctokitGitHubIssueWriter>();
builder.Services.AddScoped<GitHubIssueService>();
builder.Services.AddSingleton<IGitHubFixWriter>(sp => new OctokitGitHubFixWriter(sp.GetRequiredService<IOptions<GitHubOptions>>()));
builder.Services.AddSingleton<IFixer, ReadmeFixer>();
builder.Services.AddSingleton<IFixer, GitignoreFixer>();
builder.Services.AddSingleton<IFixer, CiFixer>();
builder.Services.AddSingleton<IFixer, DescriptionFixer>();
builder.Services.AddScoped<FixService>();
builder.Services.AddScoped<FixPullRequestService>();
builder.Services.AddScoped<RepositorySyncService>();
builder.Services.AddScoped<RuleService>();
builder.Services.AddScoped<IssueTracker>();
builder.Services.AddScoped<ScannerService>();

builder.Services.Configure<ScannerOptions>(builder.Configuration.GetSection(ScannerOptions.Section));
builder.Services.AddSingleton<ScanCoordinator>();
builder.Services.AddHostedService<ScanScheduler>();
builder.Services.AddHostedService<RepositorySyncScheduler>();

builder.Services.AddScoped<PasscodeService>();
builder.Services.AddScoped<RepositoryDetailService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddSingleton<ScoreCalculator>();
builder.Services.AddSingleton(TimeProvider.System);

// Checkers are stateless pure functions. New checker = one new line here.
builder.Services.AddSingleton<IChecker, ReadmeChecker>();
builder.Services.AddSingleton<IChecker, LicenseChecker>();
builder.Services.AddSingleton<IChecker, TestsChecker>();
builder.Services.AddSingleton<IChecker, CiCdChecker>();
builder.Services.AddSingleton<IChecker, GitignoreChecker>();
builder.Services.AddSingleton<IChecker, ActivityChecker>();
builder.Services.AddSingleton<IChecker, DescriptionChecker>();

var app = builder.Build();

if (!app.Services.GetRequiredService<IOptions<AuthOptions>>().Value.GitHub.IsConfigured)
    app.Logger.LogWarning(
        "GitHub sign-in is not configured (Auth:GitHub:ClientId, ClientSecret, AllowedUserId), so nobody can sign in as admin");

// A deployed API has no one to run `dotnet ef database update`, so it brings its own database up to date. This runs before the
// host starts, so the schedulers never see an old schema, and a failed migration stops the start (the host keeps the old version).
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    if (pending.Count > 0)
    {
        app.Logger.LogInformation("Applying {Count} database migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
        await db.Database.MigrateAsync();
    }
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<RequestSizeLimitMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();
app.UseMiddleware<ClientDisconnectMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Uptime pings hit this; it deliberately does not touch the database.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

app.MapControllers();

app.Run();

// Lets the integration tests use WebApplicationFactory<Program>.
public partial class Program;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RepoHealthMonitor.Api.Auth;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.GitHub;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>
/// The real application in a test host: real routing, JSON, middleware and DI, only the database is
/// swapped for the in-memory provider and the background scheduler is switched off.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string TestSecret = "test-only-signing-secret-at-least-32-characters-long";

    /// <summary>The GitHub user id allowed to become admin in tests.</summary>
    public const long AdminGitHubId = 93200501;

    private readonly string _database = Guid.NewGuid().ToString();
    private readonly string _authSecret;

    /// <summary>Replaces GitHub's pull request creation, so nothing is ever written to a repository from a test.</summary>
    public FakeGitHubFixWriter GitHubFixes { get; } = new();

    /// <summary>Replaces GitHub's issue creation, so nothing is ever written to GitHub from a test.</summary>
    public FakeGitHubIssueWriter GitHubIssues { get; } = new();

    /// <summary>Replaces GitHub's OAuth endpoints. Script it to test the admin sign-in.</summary>
    public FakeGitHubOAuthClient OAuth { get; } = new();

    /// <summary>Replaces the GitHub API, so a scan started through the app never leaves the test process.</summary>
    public FakeGitHubClient GitHub { get; } = new();

    /// <summary>The only public constructor: xUnit requires exactly one for a class fixture.</summary>
    public ApiFactory() : this(TestSecret)
    {
    }

    /// <summary>For tests that need a different (or missing) signing secret.</summary>
    internal ApiFactory(string authSecret) => _authSecret = authSecret;

    /// <summary>The application's clock. Move it to test expiry without waiting.</summary>
    public MutableClock Clock { get; } = new(DateTimeOffset.UtcNow);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing" keeps Development-only scaffolding (/dev endpoints, dev connection string) out.
        builder.UseEnvironment("Testing");
        builder.UseSetting("Scanner:Enabled", "false");
        builder.UseSetting("Auth:Jwt:Secret", _authSecret);
        builder.UseSetting("Auth:GitHub:ClientId", "test-client-id");
        builder.UseSetting("Auth:GitHub:ClientSecret", "test-client-secret");
        builder.UseSetting("Auth:GitHub:AllowedUserId", AdminGitHubId.ToString());

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_database));

            services.RemoveAll<IGitHubClient>();
            services.AddSingleton<IGitHubClient>(GitHub);

            services.RemoveAll<IGitHubFixWriter>();
            services.AddSingleton<IGitHubFixWriter>(GitHubFixes);

            services.RemoveAll<IGitHubIssueWriter>();
            services.AddSingleton<IGitHubIssueWriter>(GitHubIssues);

            services.RemoveAll<IGitHubOAuthClient>();
            services.AddSingleton<IGitHubOAuthClient>(OAuth);

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            // Pick up the test-only controller in this assembly.
            services.AddControllers().AddApplicationPart(typeof(TestAuthController).Assembly);
        });
    }

    /// <summary>Runs setup code against the same database the application uses.</summary>
    public async Task SeedAsync(Func<AppDbContext, Task> seed)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await seed(db);
        await db.SaveChangesAsync();
    }
}

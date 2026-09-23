using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RepoHealthMonitor.Api.Checkers;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>
/// A small DI container wired like <c>Program.cs</c>, on the in-memory database, so the coordinator and
/// scheduler run with real scopes. All scopes share one in-memory database.
/// </summary>
public sealed class ScanHarness : IDisposable
{
    private sealed class TestLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private readonly ServiceProvider _provider;

    public FakeGitHubClient GitHub { get; } = new();
    public MutableClock Clock { get; } = new(new DateTimeOffset(2026, 6, 3, 10, 0, 0, TimeSpan.Zero));
    public ScanCoordinator Coordinator => _provider.GetRequiredService<ScanCoordinator>();
    public IServiceScopeFactory ScopeFactory => _provider.GetRequiredService<IServiceScopeFactory>();

    public ScanHarness()
    {
        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        services.AddSingleton<IGitHubClient>(GitHub);
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IHostApplicationLifetime, TestLifetime>();

        services.AddSingleton<ScoreCalculator>();
        services.AddSingleton<IChecker, ReadmeChecker>();
        services.AddSingleton<IChecker, LicenseChecker>();
        services.AddSingleton<IChecker, TestsChecker>();
        services.AddSingleton<IChecker, CiCdChecker>();
        services.AddSingleton<IChecker, GitignoreChecker>();
        services.AddSingleton<IChecker, ActivityChecker>();
        services.AddSingleton<IChecker, DescriptionChecker>();

        services.AddScoped<RepositorySyncService>();
        services.AddScoped<RuleService>();
        services.AddScoped<IssueTracker>();
        services.AddScoped<ScannerService>();
        services.AddSingleton<ScanCoordinator>();

        _provider = services.BuildServiceProvider();
    }

    public ScanScheduler CreateScheduler(ScannerOptions options, IServiceScopeFactory? scopes = null) => new(
        Coordinator,
        scopes ?? _provider.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(options),
        Clock,
        NullLogger<ScanScheduler>.Instance);

    /// <summary>Runs <paramref name="action"/> with a fresh database context, like a request would.</summary>
    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = _provider.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>A repository that passes every check.</summary>
    public RepositoryData Good(string name) => new()
    {
        Name = name,
        Description = "A useful project",
        ReadmeContent = "# Demo\n" + new string('x', 250) + "\n## Installation\nx\n## Usage\nx\n## License\nMIT\n",
        LicenseSpdxId = "MIT",
        GitignoreContent = "bin/\nobj/\n.env\n",
        FilePaths = [".gitignore", ".github/workflows/ci.yml", "tests/a.test.ts"],
        LastCommitAt = Clock.GetUtcNow().AddDays(-1),
    };

    public void Dispose() => _provider.Dispose();
}

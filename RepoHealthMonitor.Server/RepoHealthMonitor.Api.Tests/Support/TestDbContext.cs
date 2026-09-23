using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;

namespace RepoHealthMonitor.Api.Tests.Support;

/// <summary>
/// The real <see cref="AppDbContext"/> on the EF in-memory provider. No test-only mapping, so tests
/// exercise the same model as production. It does not enforce database-level constraints such as the
/// unique index on open issues; those are covered by running against Postgres.
/// </summary>
public static class TestDbContext
{
    public static AppDbContext Create(string? databaseName = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName ?? Guid.NewGuid().ToString())
            .Options);
}

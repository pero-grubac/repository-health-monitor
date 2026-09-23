using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    private static readonly JsonSerializerOptions ChecksJson = new();

    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<ScanRun> ScanRuns => Set<ScanRun>();
    public DbSet<ScanResult> ScanResults => Set<ScanResult>();
    public DbSet<CheckResult> CheckResults => Set<CheckResult>();
    public DbSet<Issue> Issues => Set<Issue>();
    public DbSet<RuleConfig> RuleConfigs => Set<RuleConfig>();
    public DbSet<Passcode> Passcodes => Set<Passcode>();
    public DbSet<SecurityState> SecurityState => Set<SecurityState>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Readable enum values in the database instead of magic integers.
        builder.Properties<Severity>().HaveConversion<string>();
        builder.Properties<TriggerType>().HaveConversion<string>();
        builder.Properties<ScanStatus>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Repository>(e =>
        {
            e.HasIndex(x => x.GitHubId).IsUnique();
            e.HasIndex(x => x.FullName);

            // The last line of defence: whatever the code does, a private repository cannot be stored as shared.
            e.ToTable(t => t.HasCheckConstraint(
                "CK_Repositories_PrivateIsNeverShared",
                "NOT \"IsPrivate\" OR (NOT \"IsPublic\" AND NOT \"IsFriendVisible\")"));
        });

        b.Entity<ScanResult>(e =>
        {
            e.HasOne(x => x.ScanRun).WithMany(x => x.Results).HasForeignKey(x => x.ScanRunId);
            e.HasOne(x => x.Repository).WithMany(x => x.ScanResults).HasForeignKey(x => x.RepositoryId);
            // History queries: latest results for a repository.
            e.HasIndex(x => new { x.RepositoryId, x.ScannedAt });
        });

        b.Entity<CheckResult>(e =>
        {
            e.HasOne(x => x.ScanResult).WithMany(x => x.CheckResults).HasForeignKey(x => x.ScanResultId);
        });

        b.Entity<Issue>(e =>
        {
            // Dedupe: only one *open* issue per repository + checker + code.
            e.HasIndex(x => new { x.RepositoryId, x.CheckerKey, x.Code })
                .IsUnique()
                .HasFilter("\"ClosedAt\" IS NULL");
        });

        b.Entity<RuleConfig>(e =>
        {
            e.HasIndex(x => x.RepositoryId);

            // Stored as jsonb text through an explicit converter. Npgsql's automatic mapping of a
            // Dictionary needs a global opt-in, and this works the same on every provider.
            // The comparer lets EF notice in-place edits like Checks["readme"] = ...
            e.Property(x => x.Checks)
                .HasColumnType("jsonb")
                .HasConversion(
                    v => JsonSerializer.Serialize(v, ChecksJson),
                    v => JsonSerializer.Deserialize<Dictionary<string, CheckSetting>>(v, ChecksJson) ?? new(),
                    new ValueComparer<Dictionary<string, CheckSetting>>(
                        (a, c) => JsonSerializer.Serialize(a, ChecksJson) == JsonSerializer.Serialize(c, ChecksJson),
                        v => JsonSerializer.Serialize(v, ChecksJson).GetHashCode(),
                        v => JsonSerializer.Deserialize<Dictionary<string, CheckSetting>>(
                            JsonSerializer.Serialize(v, ChecksJson), ChecksJson)!));
        });

        b.Entity<Passcode>(e =>
        {
            e.HasIndex(x => x.CodeHash).IsUnique();
        });
    }
}

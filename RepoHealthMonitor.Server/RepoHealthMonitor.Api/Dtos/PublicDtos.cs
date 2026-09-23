using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Dtos;

// What a guest may see. Deliberately no per-check results, issues or rules: those are for friends and admin.

public record PublicRepoDto(
    int Id,
    string Name,
    string? Description,
    string? Language,
    string HtmlUrl,
    int? Score,
    HealthStatus? Status,
    DateTimeOffset? LastScannedAt)
{
    public static PublicRepoDto From(Repository r) => new(
        r.Id, r.Name, r.Description, r.Language, r.HtmlUrl, r.LatestScore,
        r.LatestScore is null ? null : ScoreCalculator.StatusFor(r.LatestScore.Value),
        r.LastScannedAt);
}

public record PublicSummaryDto(
    int RepositoryCount,
    int? AverageScore,
    int Passing,
    int Warning,
    int Critical,
    DateTimeOffset? LastScanAt);

public record PublicReposResponse(PublicSummaryDto Summary, IReadOnlyList<PublicRepoDto> Repos);

public record ScorePointDto(DateTimeOffset ScannedAt, int Score);

public record PublicRepoDetailDto(PublicRepoDto Repo, IReadOnlyList<ScorePointDto> History);

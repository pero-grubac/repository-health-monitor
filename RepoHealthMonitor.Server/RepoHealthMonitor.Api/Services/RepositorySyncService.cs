using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Data;
using RepoHealthMonitor.Api.GitHub;
using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

public record SyncResult(int Added, int Updated, int Removed);

/// <summary>Keeps the local repository list in step with the user's repositories on GitHub.</summary>
public class RepositorySyncService(IGitHubClient github, AppDbContext db)
{
    public async Task<SyncResult> SyncAsync(CancellationToken ct = default) =>
        await SyncAsync(await github.GetRepositoriesAsync(ct), ct);

    /// <summary>Syncs against an already fetched list, so a scan can reuse one GitHub call.</summary>
    public async Task<SyncResult> SyncAsync(IReadOnlyList<GitHubRepoInfo> remote, CancellationToken ct = default)
    {
        var local = await db.Repositories.ToDictionaryAsync(r => r.GitHubId, ct);

        int added = 0, updated = 0;
        foreach (var info in remote)
        {
            if (local.TryGetValue(info.Id, out var repo))
            {
                // Refresh GitHub-owned fields only. Tracking and visibility are the admin's decisions.
                Refresh(repo, info);
                updated++;
            }
            else
            {
                var created = new Repository
                {
                    GitHubId = info.Id,
                    Name = info.Name,
                    FullName = info.FullName,
                    HtmlUrl = info.HtmlUrl,
                    IsTracked = !info.IsFork && !info.IsArchived,
                    // Hidden until the admin opts in.
                    IsPublic = false,
                    IsFriendVisible = false,
                };
                Refresh(created, info);
                db.Repositories.Add(created);
                added++;
            }
        }

        // Deleted or turned private: stop scanning and make sure nobody can still see it.
        var remoteIds = remote.Select(r => r.Id).ToHashSet();
        var gone = local.Values.Where(r => !remoteIds.Contains(r.GitHubId) && (r.IsTracked || r.IsPublic || r.IsFriendVisible)).ToList();
        foreach (var repo in gone)
        {
            repo.IsTracked = false;
            repo.IsPublic = false;
            repo.IsFriendVisible = false;
        }

        await db.SaveChangesAsync(ct);
        return new SyncResult(added, updated, gone.Count);
    }

    /// <summary>
    /// Copies the GitHub-owned fields. A repository that is private on GitHub is pulled out of every audience
    /// right here, whatever it was before (it may have been public a moment ago), and its description, which
    /// nothing needs, is not kept.
    /// </summary>
    private static void Refresh(Repository repo, GitHubRepoInfo info)
    {
        repo.Name = info.Name;
        repo.FullName = info.FullName;
        repo.Language = info.Language;
        repo.HtmlUrl = info.HtmlUrl;
        repo.IsFork = info.IsFork;
        repo.IsArchived = info.IsArchived;
        repo.IsPrivate = info.IsPrivate;

        repo.Description = info.IsPrivate ? null : info.Description;
        if (info.IsPrivate)
            repo.SetAudience(Audience.Hidden);
    }
}

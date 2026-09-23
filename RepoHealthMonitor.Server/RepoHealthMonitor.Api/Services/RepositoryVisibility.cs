using RepoHealthMonitor.Api.Models;

namespace RepoHealthMonitor.Api.Services;

/// <summary>
/// The one place that decides which repositories an audience may see. Every guest or friend endpoint goes
/// through these, so the rules cannot drift apart. A repository that is not tracked is never shown to anyone
/// but the admin: it is no longer scanned, so its data would be stale. A repository that is private on GitHub is
/// never shown to anyone but the admin either, whatever its flags say.
/// </summary>
public static class RepositoryVisibility
{
    /// <summary>Public, tracked, and not private on GitHub.</summary>
    public static IQueryable<Repository> VisibleToGuests(this IQueryable<Repository> repositories) =>
        repositories.Where(r => r.IsTracked && !r.IsPrivate && r.IsPublic);

    /// <summary>Public or friends-only, tracked, and not private on GitHub. Friends see everything guests see, and more.</summary>
    public static IQueryable<Repository> VisibleToFriends(this IQueryable<Repository> repositories) =>
        repositories.Where(r => r.IsTracked && !r.IsPrivate && (r.IsPublic || r.IsFriendVisible));

    /// <summary>
    /// Sets who can see a repository. Hidden is neither flag, Friends is the friends-only flag, and Public is the
    /// public flag alone (guests being allowed already implies friends are). A private repository can only be Hidden.
    /// </summary>
    public static void SetAudience(this Repository repository, Audience audience)
    {
        // An undefined value must never quietly become "hidden": fail loudly instead.
        if (!Enum.IsDefined(audience))
            throw new ArgumentOutOfRangeException(nameof(audience), audience, "Not a known audience.");

        if (repository.IsPrivate && audience != Audience.Hidden)
            throw new InvalidOperationException($"{repository.Name} is private on GitHub and cannot be shared with anyone.");

        repository.IsPublic = audience == Audience.Public;
        repository.IsFriendVisible = audience == Audience.Friends;
    }

    /// <summary>The audience a repository's flags describe. Public wins if both flags are somehow set.</summary>
    public static Audience AudienceOf(this Repository repository) =>
        repository.IsPublic ? Audience.Public : repository.IsFriendVisible ? Audience.Friends : Audience.Hidden;
}

using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Services;

namespace RepoHealthMonitor.Api.Tests.Services;

public class RepositoryVisibilityTests
{
    private static Repository NewRepo() => new() { Name = "r", FullName = "o/r", HtmlUrl = "https://github.com/o/r" };

    [Theory]
    [InlineData(Audience.Hidden, false, false)]
    [InlineData(Audience.Friends, false, true)]
    [InlineData(Audience.Public, true, false)]
    public void EachAudience_SetsExactlyItsOwnFlags(Audience audience, bool isPublic, bool isFriend)
    {
        var repo = NewRepo();
        repo.IsPublic = true;
        repo.IsFriendVisible = true; // whatever was there before is fully replaced

        repo.SetAudience(audience);

        Assert.Equal(isPublic, repo.IsPublic);
        Assert.Equal(isFriend, repo.IsFriendVisible);
        Assert.Equal(audience, repo.AudienceOf());
    }

    [Theory]
    [InlineData(3)]   // "Public,Friends" parsed as a combination
    [InlineData(-1)]
    [InlineData(99)]
    public void AnUndefinedAudience_IsRefusedInsteadOfQuietlyHidingTheRepo(int value)
    {
        var repo = NewRepo();
        repo.SetAudience(Audience.Public);

        Assert.Throws<ArgumentOutOfRangeException>(() => repo.SetAudience((Audience)value));

        Assert.Equal(Audience.Public, repo.AudienceOf()); // untouched
    }

    [Fact]
    public void PublicWinsIfBothFlagsAreSomehowSet()
    {
        var repo = NewRepo();
        repo.IsPublic = true;
        repo.IsFriendVisible = true;

        Assert.Equal(Audience.Public, repo.AudienceOf());
    }

    // ---- private repositories ----------------------------------------------------------------------

    private static Repository PrivateRepo() { var repo = NewRepo(); repo.IsPrivate = true; return repo; }

    [Theory]
    [InlineData(Audience.Public)]
    [InlineData(Audience.Friends)]
    public void APrivateRepo_CannotBeSharedAndIsLeftUntouched(Audience audience)
    {
        var repo = PrivateRepo();

        Assert.Throws<InvalidOperationException>(() => repo.SetAudience(audience));

        Assert.False(repo.IsPublic);
        Assert.False(repo.IsFriendVisible);
    }

    [Fact]
    public void APrivateRepo_CanBeSetHidden()
    {
        var repo = PrivateRepo();

        repo.SetAudience(Audience.Hidden);

        Assert.Equal(Audience.Hidden, repo.AudienceOf());
    }

    [Fact]
    public void TheGuestAndFriendQueries_ExcludePrivateReposWhateverTheirFlagsSay()
    {
        var open = NewRepo(); open.Name = "open"; open.IsTracked = true; open.IsPublic = true;
        var friends = NewRepo(); friends.Name = "friends"; friends.IsTracked = true; friends.IsFriendVisible = true;
        // Not states the code can create: private repositories that are marked as shared anyway.
        var leakyPublic = PrivateRepo(); leakyPublic.Name = "leaky-public"; leakyPublic.IsTracked = true; leakyPublic.IsPublic = true;
        var leakyFriends = PrivateRepo(); leakyFriends.Name = "leaky-friends"; leakyFriends.IsTracked = true; leakyFriends.IsFriendVisible = true;
        var all = new[] { open, friends, leakyPublic, leakyFriends }.AsQueryable();

        Assert.Equal(["open"], all.VisibleToGuests().Select(r => r.Name).ToList());
        Assert.Equal(["open", "friends"], all.VisibleToFriends().Select(r => r.Name).ToList());
    }
}

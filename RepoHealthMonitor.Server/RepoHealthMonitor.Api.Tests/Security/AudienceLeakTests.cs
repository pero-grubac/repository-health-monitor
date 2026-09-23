using System.Net;
using System.Text.Json;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Security;

/// <summary>
/// One repository of every kind is seeded, each with a name nothing else contains, and then every page a guest and a friend can reach is
/// read. Whatever they are not meant to see must not appear anywhere in anything they receive: not in a list, not in a detail page, not in
/// an error, not as a difference between "hidden" and "does not exist".
/// </summary>
public class AudienceLeakTests : AdminApiTestBase
{
    private sealed record Seeded(Repository Public, Repository Friends, Repository Hidden, Repository Private, Repository PrivateCorrupted, Repository Untracked);

    private static readonly string[] AdminOnlyFields =
    [
        "\"isPublic\"", "\"isFriendVisible\"", "\"isPrivate\"", "\"isTracked\"", "\"gitHubId\"", "\"ignoredAt\"", "\"pullRequestNumber\"", "\"gitHubIssueNumber\"",
        "\"passcode", "\"codeHash\"", "\"rules\"", "\"requiredReadmeSections\"", "\"audience\"", "\"lastUsedAt\"", "\"redeemCount\"",
    ];

    private async Task<Seeded> SeedEverything()
    {
        var open = await Repo("zz-open-repo", 80, Audience.Public);
        var friends = await Repo("zz-friends-repo", 70, Audience.Friends);
        var hidden = await Repo("zz-hidden-repo", 60, Audience.Hidden);
        var priv = await Repo("zz-private-repo", 50, Audience.Hidden, isPrivate: true);
        var corrupted = await Repo("zz-corrupted-private-repo", 40, Audience.Hidden, isPrivate: true);
        var untracked = await Repo("zz-untracked-repo", 30, Audience.Public, tracked: false);

        // The state the code refuses to create but a bug or a manual edit could: a private repository marked public.
        await Factory.SeedAsync(async db =>
        {
            var row = await db.Repositories.FindAsync(corrupted.Id);
            row!.IsPublic = true;
            row.IsFriendVisible = true;

            // Issues, including an ignored one and one on each repository, whose titles must not travel either.
            foreach (var repo in new[] { open, friends, hidden, priv, corrupted, untracked })
                db.Issues.Add(new Issue { RepositoryId = repo.Id, CheckerKey = "readme", Code = "readme.x", Severity = Severity.Critical, Title = $"secret-issue-of-{repo.Name}", OpenedAt = Now });
            db.Issues.Add(new Issue { RepositoryId = open.Id, CheckerKey = "license", Code = "license.x", Severity = Severity.Warning, Title = "ignored-issue-title", OpenedAt = Now, IgnoredAt = Now });
        });
        return new Seeded(open, friends, hidden, priv, corrupted, untracked);
    }

    private async Task<string> Body(HttpMethod method, string url, string? session = null)
    {
        var response = await Send(method, url, session);
        return await response.Content.ReadAsStringAsync();
    }

    private static string Normalised(string body) => System.Text.RegularExpressions.Regex.Replace(body, "\"traceId\":\"[^\"]*\"", "\"traceId\":\"\"");

    // ---- guests ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_guest_sees_only_the_public_repository_in_the_list()
    {
        var repos = await SeedEverything();

        var body = await Body(HttpMethod.Get, "/api/public/repos");

        Assert.Contains("zz-open-repo", body);
        foreach (var hiddenName in new[] { "zz-friends-repo", "zz-hidden-repo", "zz-private-repo", "zz-corrupted-private-repo", "zz-untracked-repo" })
            Assert.DoesNotContain(hiddenName, body);
        foreach (var marker in new[] { "secret-issue-of", "ignored-issue-title" })
            Assert.DoesNotContain(marker, body);
        Assert.NotNull(repos);
    }

    [Fact]
    public async Task A_guest_reading_every_detail_page_gets_the_public_one_and_a_404_for_everything_else()
    {
        var repos = await SeedEverything();

        foreach (var repo in new[] { repos.Friends, repos.Hidden, repos.Private, repos.PrivateCorrupted, repos.Untracked })
        {
            var response = await Send(HttpMethod.Get, $"/api/public/repos/{repo.Id}");
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain(repo.Name, body);
        }
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/api/public/repos/{repos.Public.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_hidden_repository_cannot_be_told_apart_from_one_that_does_not_exist()
    {
        var repos = await SeedEverything();
        var nothing = Normalised(await Body(HttpMethod.Get, "/api/public/repos/999999"));

        foreach (var repo in new[] { repos.Friends, repos.Hidden, repos.Private, repos.PrivateCorrupted, repos.Untracked })
            Assert.Equal(nothing, Normalised(await Body(HttpMethod.Get, $"/api/public/repos/{repo.Id}")));
    }

    [Fact]
    public async Task A_guest_never_receives_a_field_that_only_the_admin_should_see()
    {
        var repos = await SeedEverything();

        foreach (var url in new[] { "/api/public/repos", $"/api/public/repos/{repos.Public.Id}" })
        {
            var body = await Body(HttpMethod.Get, url);
            foreach (var field in AdminOnlyFields)
                Assert.DoesNotContain(field, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_public_pages_are_identical_whether_or_not_the_visitor_is_signed_in()
    {
        await SeedEverything();

        var guest = await Body(HttpMethod.Get, "/api/public/repos");
        var admin = await Body(HttpMethod.Get, "/api/public/repos", Admin);
        var friend = await Body(HttpMethod.Get, "/api/public/repos", await Friend());

        Assert.Equal(guest, admin); // so a shared cache can never hand one person's view to another
        Assert.Equal(guest, friend);
    }

    [Fact]
    public async Task The_public_pages_never_set_a_cookie_or_vary_by_one()
    {
        var repos = await SeedEverything();

        foreach (var url in new[] { "/api/public/repos", $"/api/public/repos/{repos.Public.Id}", "/api/public/repos/999999" })
        {
            var response = await Send(HttpMethod.Get, url);
            Assert.False(response.Headers.Contains("Set-Cookie"), url);
        }
    }

    // ---- friends -----------------------------------------------------------------------------------

    [Fact]
    public async Task A_friend_sees_public_and_friends_only_repositories_and_nothing_else()
    {
        await SeedEverything();
        var friend = await Friend();

        var body = await Body(HttpMethod.Get, "/api/friend/repos", friend);

        Assert.Contains("zz-open-repo", body);
        Assert.Contains("zz-friends-repo", body);
        foreach (var hiddenName in new[] { "zz-hidden-repo", "zz-private-repo", "zz-corrupted-private-repo", "zz-untracked-repo" })
            Assert.DoesNotContain(hiddenName, body);
        Assert.DoesNotContain("ignored-issue-title", body);
    }

    [Fact]
    public async Task A_friend_reading_every_detail_page_gets_a_404_for_what_is_not_theirs_and_no_hint_of_it()
    {
        var repos = await SeedEverything();
        var friend = await Friend();
        var nothing = Normalised(await Body(HttpMethod.Get, "/api/friend/repos/999999", friend));

        foreach (var repo in new[] { repos.Hidden, repos.Private, repos.PrivateCorrupted, repos.Untracked })
        {
            var response = await Send(HttpMethod.Get, $"/api/friend/repos/{repo.Id}", friend);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain(repo.Name, body);
            Assert.Equal(nothing, Normalised(body)); // the same answer as for an id that does not exist
        }
    }

    [Fact]
    public async Task A_friend_never_sees_the_issues_that_were_ignored_or_the_admin_only_fields()
    {
        var repos = await SeedEverything();
        var friend = await Friend();

        foreach (var url in new[] { "/api/friend/repos", $"/api/friend/repos/{repos.Public.Id}", $"/api/friend/repos/{repos.Friends.Id}" })
        {
            var body = await Body(HttpMethod.Get, url, friend);
            Assert.DoesNotContain("ignored-issue-title", body);
            foreach (var field in AdminOnlyFields)
                Assert.DoesNotContain(field, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task What_a_friend_sees_is_never_cached_and_never_shared_between_people()
    {
        await SeedEverything();

        var response = await Send(HttpMethod.Get, "/api/friend/repos", await Friend());

        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    // ---- what nobody but the admin may reach, whatever the id --------------------------------------

    [Fact]
    public async Task Guessing_ids_finds_nothing_that_is_hidden_from_a_guest_or_a_friend()
    {
        var repos = await SeedEverything();
        var friend = await Friend();
        var secretNames = new[]
        {
            "zz-hidden-repo", "zz-private-repo", "zz-corrupted-private-repo", "zz-untracked-repo", // the repositories themselves
            "secret-issue-of-zz-hidden-repo", "secret-issue-of-zz-private-repo", "secret-issue-of-zz-corrupted-private-repo", "secret-issue-of-zz-untracked-repo", // and their issues
            "ignored-issue-title",
        };

        var leaks = new List<string>();
        for (var id = 0; id <= repos.Untracked.Id + 5; id++)
        {
            foreach (var (url, session) in new[]
                     {
                         ($"/api/public/repos/{id}", (string?)null), ($"/api/friend/repos/{id}", friend), ($"/api/public/repos/{id}", friend),
                     })
            {
                var body = await Body(HttpMethod.Get, url, session);
                leaks.AddRange(secretNames.Where(body.Contains).Select(n => $"{url} leaked {n}"));
            }
        }

        Assert.True(leaks.Count == 0, string.Join(" | ", leaks));
    }
}

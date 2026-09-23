using Microsoft.EntityFrameworkCore;
using RepoHealthMonitor.Api.Models;
using RepoHealthMonitor.Api.Tests.Support;

namespace RepoHealthMonitor.Api.Tests.Data;

public class RuleConfigPersistenceTests
{
    private readonly string _database = Guid.NewGuid().ToString();

    [Fact]
    public async Task CheckSettings_SurviveASaveAndReloadIncludingEnums()
    {
        await using (var write = TestDbContext.Create(_database))
        {
            write.RuleConfigs.Add(new RuleConfig
            {
                Checks = { ["readme"] = new CheckSetting { Enabled = false, MaxScore = 30, Severity = Severity.Critical } },
            });
            await write.SaveChangesAsync();
        }

        await using var read = TestDbContext.Create(_database);
        var setting = (await read.RuleConfigs.SingleAsync()).Checks["readme"];

        Assert.False(setting.Enabled);
        Assert.Equal(30, setting.MaxScore);
        Assert.Equal(Severity.Critical, setting.Severity);
    }

    [Fact]
    public async Task EditingTheDictionaryInPlace_IsPersisted()
    {
        await using (var seed = TestDbContext.Create(_database))
        {
            seed.RuleConfigs.Add(new RuleConfig());
            await seed.SaveChangesAsync();
        }

        await using (var edit = TestDbContext.Create(_database))
        {
            var rules = await edit.RuleConfigs.SingleAsync();
            rules.Checks["tests"] = new CheckSetting { Enabled = false };
            await edit.SaveChangesAsync();
        }

        await using var read = TestDbContext.Create(_database);
        Assert.False((await read.RuleConfigs.SingleAsync()).Checks["tests"].Enabled);
    }

    [Fact]
    public async Task RequiredSections_SurviveASaveAndReload()
    {
        await using (var write = TestDbContext.Create(_database))
        {
            write.RuleConfigs.Add(new RuleConfig { RequiredReadmeSections = ["license"] });
            await write.SaveChangesAsync();
        }

        await using var read = TestDbContext.Create(_database);
        Assert.Equal(["license"], (await read.RuleConfigs.SingleAsync()).RequiredReadmeSections);
    }
}

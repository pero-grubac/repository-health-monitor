using Microsoft.Extensions.Configuration;

namespace RepoHealthMonitor.Api.Tests;

public class ProductionSettingsTests
{
    private const string ConnectionString = "Host=db;Database=repohealth;Username=app;Password=secret";

    private static IConfiguration Config(string? connectionString, string? allowedHosts) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = connectionString,
                ["AllowedHosts"] = allowedHosts,
            })
            .Build();

    [Theory]
    [InlineData("repohealth-api.onrender.com")]
    [InlineData("repohealth-api.onrender.com;api.example.com")]
    [InlineData("*.onrender.com")]
    public void A_complete_configuration_has_no_problems(string allowedHosts)
    {
        Assert.Empty(ProductionSettings.Problems(Config(ConnectionString, allowedHosts)));
        ProductionSettings.EnsureValid(Config(ConnectionString, allowedHosts));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_connection_string_is_refused(string? connectionString)
    {
        var problem = Assert.Single(ProductionSettings.Problems(Config(connectionString, "api.example.com")));
        Assert.Contains("ConnectionStrings__Default", problem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*")]
    [InlineData(" * ")]
    [InlineData("api.example.com;*")]
    public void Allowing_any_host_is_refused(string? allowedHosts)
    {
        var problem = Assert.Single(ProductionSettings.Problems(Config(ConnectionString, allowedHosts)));
        Assert.Contains("AllowedHosts", problem);
    }

    [Fact]
    public void Starting_with_problems_names_every_one_of_them()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ProductionSettings.EnsureValid(Config(null, "*")));

        Assert.Contains("ConnectionStrings__Default", ex.Message);
        Assert.Contains("AllowedHosts", ex.Message);
    }
}

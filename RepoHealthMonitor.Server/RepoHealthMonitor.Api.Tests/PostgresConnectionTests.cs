using Npgsql;
using RepoHealthMonitor.Api.Data;

namespace RepoHealthMonitor.Api.Tests;

public class PostgresConnectionTests
{
    private const string Secret = "npg_notARealPassword42";

    [Fact]
    public void The_url_neon_hands_out_is_read()
    {
        var c = PostgresConnection.Parse(
            $"postgresql://neondb_owner:{Secret}@ep-example-123.c-7.eu-central-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require");

        Assert.Equal("ep-example-123.c-7.eu-central-1.aws.neon.tech", c.Host);
        Assert.Equal(5432, c.Port);
        Assert.Equal("neondb", c.Database);
        Assert.Equal("neondb_owner", c.Username);
        Assert.Equal(Secret, c.Password);
        Assert.Equal(SslMode.Require, c.SslMode);
        Assert.Equal(ChannelBinding.Require, c.ChannelBinding);
    }

    [Fact]
    public void A_url_with_a_port_an_encoded_password_and_the_short_scheme_is_read()
    {
        var c = PostgresConnection.Parse("postgres://app:p%40ss%3Aw%2Frd@db.example.com:6543/repo%20health?application_name=x");

        Assert.Equal(6543, c.Port);
        Assert.Equal("p@ss:w/rd", c.Password);
        Assert.Equal("repo health", c.Database);
    }

    [Fact]
    public void The_npgsql_form_still_works()
    {
        var c = PostgresConnection.Parse($"Host=127.0.0.1;Port=15432;Database=repohealth;Username=repohealth;Password={Secret};SSL Mode=Require");

        Assert.Equal("127.0.0.1", c.Host);
        Assert.Equal(15432, c.Port);
        Assert.Equal(Secret, c.Password);
        Assert.Equal(SslMode.Require, c.SslMode);
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Database=repohealth")]
    [InlineData("postgresql://u:p@h/d")]
    public void Kerberos_is_never_attempted(string setting) =>
        Assert.Equal(GssEncryptionMode.Disable, PostgresConnection.Parse(setting).GssEncryptionMode);

    [Theory]
    [InlineData($"https://user:{Secret}@example.com/db")] // not a database URL at all, read as a broken key=value string
    [InlineData($"postgresql://user:{Secret}@host/db?sslmode=sometimes")]
    [InlineData($"postgresql://:{Secret}@host/db")]
    [InlineData($"Server=host;Pasword={Secret}")]
    public void A_setting_that_cannot_be_read_is_refused_without_repeating_it(string setting)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PostgresConnection.Parse(setting));

        Assert.DoesNotContain(Secret, ex.ToString());
        Assert.Null(ex.InnerException);
        Assert.Contains("ConnectionStrings:Default", ex.Message);
    }
}

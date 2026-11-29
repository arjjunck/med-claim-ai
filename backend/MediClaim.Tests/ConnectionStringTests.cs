using MediClaim.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace MediClaim.Tests;

public class ConnectionStringTests
{
    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void Uses_the_configured_connection_string_when_present()
    {
        var config = Config(new() { ["ConnectionStrings:DefaultConnection"] = "Host=db;Database=x", ["Database:Host"] = "ignored" });

        Assert.Equal("Host=db;Database=x", DependencyInjection.ResolveConnectionString(config));
    }

    [Fact]
    public void Builds_one_from_separate_settings_so_a_password_secret_can_be_injected_alone()
    {
        var config = Config(new()
        {
            ["Database:Host"] = "mediclaim.abc.eu-west-1.rds.amazonaws.com",
            ["Database:Username"] = "mediclaim",
            ["Database:Password"] = "p@ss;word=with'specials",
            ["Database:SslMode"] = "Require"
        });

        var built = new Npgsql.NpgsqlConnectionStringBuilder(DependencyInjection.ResolveConnectionString(config));

        Assert.Equal("mediclaim.abc.eu-west-1.rds.amazonaws.com", built.Host);
        Assert.Equal("p@ss;word=with'specials", built.Password); // special characters survive quoting
        Assert.Equal(Npgsql.SslMode.Require, built.SslMode);
        Assert.Equal("mediclaim_ai", built.Database);
    }
}

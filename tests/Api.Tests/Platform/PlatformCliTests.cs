using Bdaey.Api.Platform;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Platform;

/// <summary>
/// The operator's command line. It creates the first platform administrator, and its password
/// rules have to be the product's rules plus this account's own floor, not a third copy of them.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PlatformCliTests : IClassFixture<TenancyFixture>
{
    private readonly TenancyFixture _fixture;

    public PlatformCliTests(TenancyFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task A_Password_That_Is_The_Email_Is_Refused()
    {
        var email = $"cli-{Guid.NewGuid():N}"[..24] + "@bdaey.test";
        var output = new StringWriter();

        var code = await PlatformCli.TryRunAsync(
            ["platform", "create-admin", "--email", email],
            Configuration(),
            new StringReader(email),
            output);

        Assert.Equal(2, code);
        Assert.Contains("cannot be the email address", output.ToString());
        Assert.Equal(0L, await AdminCountAsync(email));
    }

    [Fact]
    public async Task A_Short_Password_Is_Refused_Even_When_The_Shared_Policy_Allows_It()
    {
        var email = $"cli-{Guid.NewGuid():N}"[..24] + "@bdaey.test";
        var output = new StringWriter();

        // Ten characters passes PasswordPolicy for a shop account; a platform administrator's
        // own password is held higher, and the CLI is where that floor lives.
        var code = await PlatformCli.TryRunAsync(
            ["platform", "create-admin", "--email", email],
            Configuration(),
            new StringReader("ten chars!"),
            output);

        Assert.Equal(2, code);
        Assert.Contains("at least 12 characters", output.ToString());
        Assert.Equal(0L, await AdminCountAsync(email));
    }

    [Fact]
    public async Task A_Good_Password_Creates_The_Administrator()
    {
        var email = $"cli-{Guid.NewGuid():N}"[..24] + "@bdaey.test";
        var output = new StringWriter();

        var code = await PlatformCli.TryRunAsync(
            ["platform", "create-admin", "--email", email],
            Configuration(),
            new StringReader("a good long platform password"),
            output);

        Assert.Equal(0, code);
        Assert.Equal(1L, await AdminCountAsync(email));
    }

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = _fixture.PlatformConnectionString,
            })
            .Build();

    private async Task<long> AdminCountAsync(string email)
    {
        await using var connection = new NpgsqlConnection(_fixture.PlatformConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*) from platform_admins where email = @email";
        command.Parameters.AddWithValue("@email", email);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}

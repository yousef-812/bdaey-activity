using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>Temporary: prints the ACL of password_reset_tokens so a failure explains itself.</summary>
[Collection(TenancyCollection.Name)]
public sealed class GrantDiagnosticTests
{
    private readonly TenancyFixture _fixture;

    public GrantDiagnosticTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Print_The_Acl()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select coalesce(array_to_string(relacl, ' | '), 'none'),
                   has_table_privilege('bdaey_platform', 'password_reset_tokens', 'INSERT'),
                   has_table_privilege('bdaey_app', 'password_reset_tokens', 'INSERT'),
                   (select count(*) from pg_roles where rolname = 'bdaey_platform')
            from pg_class where relname = 'password_reset_tokens'
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var acl = reader.GetString(0);
        var platformInsert = reader.GetBoolean(1);
        var appInsert = reader.GetBoolean(2);
        var roleCount = reader.GetInt64(3);

        Assert.Fail($"acl=[{acl}] platformInsert={platformInsert} appInsert={appInsert} platformRoles={roleCount}");
    }
}

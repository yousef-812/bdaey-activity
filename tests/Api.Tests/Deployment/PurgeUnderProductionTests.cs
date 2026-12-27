using Bdaey.Api.Tenancy;
using Bdaey.Api.Tests.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Deployment;

/// <summary>
/// The purge is a maintenance command now, not a hosted service, so a deployment has to
/// call it: the production compose runs it daily. This is that command, run the way the
/// container runs it - a Production environment and the owner's connection string - and it
/// must remove what has expired and nothing else.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class PurgeUnderProductionTests : IClassFixture<TenancyFixture>
{
    private readonly TenancyFixture _fixture;

    public PurgeUnderProductionTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task The_Purge_Command_Runs_Under_Production_And_Removes_Only_Expired_Rows()
    {
        var tenantId = TenancyFixture.TenantA;
        var userId = await FirstUserIdAsync(tenantId);
        var expired = await SeedSessionAsync(tenantId, userId, expired: true);
        var live = await SeedSessionAsync(tenantId, userId, expired: false);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Migrations"] = _fixture.OwnerConnectionString,
            })
            .Build();

        var output = new StringWriter();
        var exit = await MaintenanceCli.TryRunAsync(
            ["purge"], configuration, new ProductionEnvironment(), TextReader.Null, output);

        Assert.Equal(0, exit);
        Assert.Contains("Purged", output.ToString(), StringComparison.Ordinal);

        Assert.False(await SessionExistsAsync(tenantId, expired));
        Assert.True(await SessionExistsAsync(tenantId, live));
    }

    private async Task<Guid> FirstUserIdAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select id from users where tenant_id = @tenantId order by created_at limit 1";
        command.Parameters.AddWithValue("@tenantId", tenantId);
        var id = (Guid)(await command.ExecuteScalarAsync())!;
        await transaction.CommitAsync();
        return id;
    }

    /// <summary>Seeds one session and returns the seed its token hash was built from.</summary>
    private async Task<byte[]> SeedSessionAsync(Guid tenantId, Guid userId, bool expired)
    {
        var seed = System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N"));

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = expired
                ? "insert into sessions (tenant_id, token_hash, user_id, created_at, last_seen_at, expires_at) " +
                  "values (@tenantId, sha256(@seed::bytea), @id, now() - interval '2 hours', now() - interval '2 hours', now() - interval '1 hour')"
                : "insert into sessions (tenant_id, token_hash, user_id, created_at, last_seen_at, expires_at) " +
                  "values (@tenantId, sha256(@seed::bytea), @id, now(), now(), now() + interval '1 hour')";
            command.Parameters.AddWithValue("@tenantId", tenantId);
            command.Parameters.AddWithValue("@id", userId);
            command.Parameters.AddWithValue("@seed", seed);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return seed;
    }

    private async Task<bool> SessionExistsAsync(Guid tenantId, byte[] seed)
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "select exists (select 1 from sessions where tenant_id = @tenantId and token_hash = sha256(@seed::bytea))";
        command.Parameters.AddWithValue("@tenantId", tenantId);
        command.Parameters.AddWithValue("@seed", seed);
        var exists = (bool)(await command.ExecuteScalarAsync())!;
        await transaction.CommitAsync();
        return exists;
    }

    /// <summary>The container's environment: Production, with nothing a test would add.</summary>
    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Bdaey.Api";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

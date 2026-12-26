using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The response ordering contract: the request's transaction commits before the
/// client sees anything, so a 2xx can never describe work that was rolled back,
/// and a failed commit surfaces as a 503 with no internal detail.
///
/// The failure is forced with a deferred constraint trigger on tenant_settings:
/// the INSERT succeeds inside the request's transaction and the trigger raises
/// when that transaction commits — exactly the window the middleware protects.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class CommitOrderingTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public CommitOrderingTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    [Fact]
    public async Task Successful_Post_Returns_Created_And_Persists_The_Row()
    {
        const string key = "commit_ordering_ok";
        try
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Host = TenancyFixture.HostA;

            var response = await client.PostAsJsonAsync(
                "/api/tenancy/settings", new { key, value = new[] { "EGP" } });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            // Committed, so a later connection in the same tenant really sees it.
            Assert.Equal(1, await CountSettingAsync(TenancyFixture.TenantA, key));
        }
        finally
        {
            await DeleteSettingAsync(TenancyFixture.TenantA, key);
        }
    }

    [Fact]
    public async Task Failed_Commit_Never_Returns_2xx_And_Stores_Nothing()
    {
        const string key = "commit_ordering_failure";

        await InstallDeferredFailureTriggerAsync();
        try
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Host = TenancyFixture.HostA;

            var response = await client.PostAsJsonAsync(
                "/api/tenancy/settings", new { key, value = new[] { "EGP" } });

            Assert.False(
                response.IsSuccessStatusCode,
                $"Uncommitted work must never come back as success; got {(int)response.StatusCode}.");

            // The commit failed, so the buffered 201 is thrown away.
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

            // No internal detail: the trigger message stays in the server log.
            Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await DropDeferredFailureTriggerAsync();
        }

        // The row went down with the transaction that could not commit.
        Assert.Equal(0, await CountSettingAsync(TenancyFixture.TenantA, key));
    }

    /// <summary>
    /// A deferred constraint trigger on tenant_settings: the INSERT itself is
    /// accepted and the failure only happens at COMMIT.
    /// </summary>
    private async Task InstallDeferredFailureTriggerAsync()
    {
        await ExecuteAsOwnerAsync(
            """
            create or replace function commit_failure_probe() returns trigger
            language plpgsql as $$
            begin
                raise exception 'forced commit failure for the response ordering test';
            end;
            $$;

            create constraint trigger commit_failure_probe_trigger
                after insert on tenant_settings
                deferrable initially deferred
                for each row
                execute function commit_failure_probe();
            """);
    }

    private async Task DropDeferredFailureTriggerAsync()
    {
        await ExecuteAsOwnerAsync(
            """
            drop trigger if exists commit_failure_probe_trigger on tenant_settings;
            drop function if exists commit_failure_probe();
            """);
    }

    private async Task ExecuteAsOwnerAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Counts the stored rows for one key as bdaey_app inside a tenant
    /// transaction — the same path a request takes, so row level security applies.
    /// </summary>
    private async Task<int> CountSettingAsync(Guid tenantId, string key)
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await SetTenantContextAsync(conn, tx, tenantId);

        await using var count = conn.CreateCommand();
        count.Transaction = tx;
        count.CommandText = "select count(*) from tenant_settings where \"key\" = @key";
        count.Parameters.AddWithValue("@key", key);
        var total = Convert.ToInt32(await count.ExecuteScalarAsync());

        await tx.RollbackAsync();
        return total;
    }

    private async Task DeleteSettingAsync(Guid tenantId, string key)
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await SetTenantContextAsync(conn, tx, tenantId);

        await using var delete = conn.CreateCommand();
        delete.Transaction = tx;
        delete.CommandText = "delete from tenant_settings where \"key\" = @key";
        delete.Parameters.AddWithValue("@key", key);
        await delete.ExecuteNonQueryAsync();

        await tx.CommitAsync();
    }

    private static async Task SetTenantContextAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId)
    {
        await using var setContext = conn.CreateCommand();
        setContext.Transaction = tx;
        setContext.CommandText = "select set_config('app.tenant_id', @tid, true)";
        setContext.Parameters.AddWithValue("@tid", tenantId.ToString());
        await setContext.ExecuteNonQueryAsync();
    }
}

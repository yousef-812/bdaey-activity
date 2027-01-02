using System.Net;
using Bdaey.Api.Tenancy;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// All tenancy tests share one real PostgreSQL instance (via TenancyFixture).
/// The app runs as the `bdaey_app` database user: not a superuser, no
/// BYPASSRLS. Isolation is enforced by row level security on tenant_settings:
///   USING / WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
/// because bdaey_app holds the DML privileges but RLS restricts every statement
/// to the caller's own tenant rows.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class TenantIsolationTests : IClassFixture<TenancyApiFactory>
{
    private readonly TenancyApiFactory _factory;
    private readonly TenancyFixture _fixture;

    public TenantIsolationTests(TenancyFixture fixture, TenancyApiFactory factory)
    {
        _fixture = fixture;
        _factory = factory;
    }

    /// <summary>
    /// Proves the full isolation contract as bdaey_app: with the caller's tenant
    /// context set, the other tenant's rows are invisible (read), un-updatable
    /// (update), un-deletable (delete) and un-insertable (insert). Run against a
    /// real PostgreSQL with FORCE row level security, using the non-superuser app
    /// account.
    /// </summary>
    private async Task AssertCrossTenantIsolation(
        Guid ownTenantId,
        Guid otherTenantId,
        string ownCurrency,
        string otherCurrency)
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Baseline: with no tenant context the policy resolves to NULL, so the
        // table is default-deny and zero rows are visible.
        Assert.Equal(0, await CountAsync(conn, tx, "select count(*) from tenant_settings"));

        // Establish the caller's tenant context exactly as TenantMiddleware does.
        await SetTenantContextAsync(conn, tx, ownTenantId);

        // READ: own rows are visible; the other tenant's rows are not.
        Assert.Equal(1, await CountAsync(
            conn, tx, "select count(*) from tenant_settings where tenant_id = @t", ownTenantId));
        Assert.Equal(0, await CountAsync(
            conn, tx, "select count(*) from tenant_settings where tenant_id = @t", otherTenantId));

        // The single visible row carries the caller's own value, never the other's.
        var visibleValue = await ScalarTextAsync(
            conn, tx, "select value::text from tenant_settings where tenant_id = @t", ownTenantId);
        Assert.Contains(ownCurrency, visibleValue);
        Assert.DoesNotContain(otherCurrency, visibleValue);

        // UPDATE: the other tenant's rows are filtered out by USING, so nothing
        // changes (0 rows affected) — the other tenant's data cannot be modified.
        await using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = "update tenant_settings set value = '\"hacked\"'::jsonb where tenant_id = @t";
            update.Parameters.AddWithValue("@t", otherTenantId);
            var affected = await update.ExecuteNonQueryAsync();
            Assert.Equal(0, affected);
        }

        // INSERT: a row stamped with the other tenant id violates WITH CHECK,
        // so the insert is rejected by row level security (SQLSTATE 42501).
        var insertFailure = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "insert into tenant_settings (tenant_id, key, value) values (@t, 'probe', '\"x\"'::jsonb)";
            insert.Parameters.AddWithValue("@t", otherTenantId);
            await insert.ExecuteNonQueryAsync();
        });
        Assert.Equal("42501", insertFailure.SqlState);

        // The failed statement aborts the transaction; roll back so nothing persists.
        await tx.RollbackAsync();

        // DELETE, committed: the row that survives has to be proven against
        // stored state, not against a write that is still pending.
        try
        {
            await using (var deleteConn = new NpgsqlConnection(_fixture.AppConnectionString))
            {
                await deleteConn.OpenAsync();
                await using var deleteTx = await deleteConn.BeginTransactionAsync();
                await SetTenantContextAsync(deleteConn, deleteTx, ownTenantId);

                // A delete aimed at the other tenant's rows: USING filters them
                // out, so the statement succeeds and removes nothing.
                await using (var deleteOther = deleteConn.CreateCommand())
                {
                    deleteOther.Transaction = deleteTx;
                    deleteOther.CommandText = "delete from tenant_settings where tenant_id = @t";
                    deleteOther.Parameters.AddWithValue("@t", otherTenantId);
                    Assert.Equal(0, await deleteOther.ExecuteNonQueryAsync());
                }

                // An unqualified delete can only reach the caller's own rows:
                // exactly one row goes, although the table holds one per tenant.
                int deleted;
                await using (var deleteAll = deleteConn.CreateCommand())
                {
                    deleteAll.Transaction = deleteTx;
                    deleteAll.CommandText = "delete from tenant_settings";
                    deleted = await deleteAll.ExecuteNonQueryAsync();
                }

                Assert.Equal(1, deleted);
                Assert.Equal(
                    0, await CountAsync(deleteConn, deleteTx, "select count(*) from tenant_settings"));

                await deleteTx.CommitAsync();
            }

            // Read back as the other tenant: its row is still there, unchanged.
            await using (var otherConn = new NpgsqlConnection(_fixture.AppConnectionString))
            {
                await otherConn.OpenAsync();
                await using var otherTx = await otherConn.BeginTransactionAsync();
                await SetTenantContextAsync(otherConn, otherTx, otherTenantId);

                Assert.Equal(1, await CountAsync(
                    otherConn, otherTx,
                    "select count(*) from tenant_settings where tenant_id = @t", otherTenantId));

                var otherValue = await ScalarTextAsync(
                    otherConn, otherTx,
                    "select value::text from tenant_settings where tenant_id = @t", otherTenantId);
                Assert.Contains(otherCurrency, otherValue);
                Assert.DoesNotContain("hacked", otherValue, StringComparison.Ordinal);

                await otherTx.RollbackAsync();
            }
        }
        finally
        {
            // Put back the row this test deleted, so the shared fixture is unchanged
            // for every other test in the collection.
            await RestoreSettingAsync(ownTenantId, "currency", $"[\"{ownCurrency}\"]");
        }
    }

    [Fact]
    public async Task TenantA_Cannot_Read_TenantBs_Settings()
    {
        // Scoped to Tenant A: Tenant B's settings must be unreadable, un-updatable,
        // un-deletable and un-insertable. A only ever sees its own currency (EGP),
        // never B's (USD).
        await AssertCrossTenantIsolation(TenancyFixture.TenantA, TenancyFixture.TenantB, "EGP", "USD");
    }

    [Fact]
    public async Task TenantB_Cannot_Read_TenantAs_Settings()
    {
        // Scoped to Tenant B: Tenant A's settings must be unreadable, un-updatable,
        // un-deletable and un-insertable. B only ever sees its own currency (USD),
        // never A's (EGP).
        await AssertCrossTenantIsolation(TenancyFixture.TenantB, TenancyFixture.TenantA, "USD", "EGP");
    }

    [Fact]
    public async Task Unknown_Domain_Rejected()
    {
        var client = _factory.CreateClient(); client.DefaultRequestHeaders.Host = "unknown.invalid";
        var response = await client.GetAsync("/api/tenancy/me");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_Host_Rejected()
    {
        var client = _factory.CreateClient(); client.DefaultRequestHeaders.Host = "nonexistent.store";
        var response = await client.GetAsync("/api/tenancy/me");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// The unknown-domain 404 must be the *only* 404. Any other failure during
    /// tenant resolution (here: the database is unreachable) has to surface as a
    /// 503, and the client must not receive any internal detail — the reason is
    /// logged server-side only.
    /// </summary>
    [Fact]
    public async Task ServerSideError_Returns503_WithoutLeakingDetails()
    {
        // A host that exists in a healthy database, but the App connection string
        // points at a dead endpoint, so resolution fails with a server-side error
        // rather than resolving or reaching the "unknown domain" branch.
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting(
                "ConnectionStrings:App",
                "Host=127.0.0.1;Port=1;Database=bdaey;Username=bdaey_app;Password=unused"));

        var client = factory.CreateClient();
        // This factory is its own, so it does not get the token TenancyApiFactory adds.
        client.DefaultRequestHeaders.Add(
            "X-Bdaey-Internal", InternalTenantHeader.DevelopmentDefault);
        client.DefaultRequestHeaders.Host = "acme.test";

        var response = await client.GetAsync("/api/tenancy/me");

        // Only an unknown domain is a 404; every other error must be a 503.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        // No internal detail (host, port, user, exception) may reach the client.
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
        Assert.DoesNotContain("bdaey_app", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_Sequential_Requests_Dont_Leak_Tenant_Context()
    {
        // First: Host A → tenant A
        var clientA = _factory.CreateClient(); clientA.DefaultRequestHeaders.Host = TenancyFixture.HostA;
        var respA = await clientA.GetAsync("/api/tenancy/me");
        Assert.Equal(HttpStatusCode.OK, respA.StatusCode);
        var bodyA = await respA.Content.ReadAsStringAsync();
        var docA = JsonDocument.Parse(bodyA);
        var tenantIdA = docA.RootElement.GetProperty("tenantId").GetGuid();

        // Second: Host B → tenant B (session committed/disposed between)
        var clientB = _factory.CreateClient(); clientB.DefaultRequestHeaders.Host = TenancyFixture.HostB;
        var respB = await clientB.GetAsync("/api/tenancy/me");
        Assert.Equal(HttpStatusCode.OK, respB.StatusCode);
        var bodyB = await respB.Content.ReadAsStringAsync();
        var docB = JsonDocument.Parse(bodyB);
        var tenantIdB = docB.RootElement.GetProperty("tenantId").GetGuid();

        Assert.Equal(TenancyFixture.TenantA, tenantIdA);
        Assert.Equal(TenancyFixture.TenantB, tenantIdB);
        Assert.NotEqual(tenantIdA, tenantIdB);
    }

    [Fact]
    public async Task Anonymous_Endpoints_Accessible()
    {
        var client = _factory.CreateClient(); // no custom host → anonymous endpoints
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var root = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
    }

    private static async Task SetTenantContextAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid tenantId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "select set_config('app.tenant_id', @tid, true)";
        cmd.Parameters.AddWithValue("@tid", tenantId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Re-inserts one tenant setting through the app user, with the tenant context
    /// set, so the shared fixture is left exactly as it was found.
    /// </summary>
    private async Task RestoreSettingAsync(Guid tenantId, string key, string json)
    {
        await using var conn = new NpgsqlConnection(_fixture.AppConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await SetTenantContextAsync(conn, tx, tenantId);

        await using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText =
            "insert into tenant_settings (tenant_id, key, value) values (@t, @k, cast(@v as jsonb)) " +
            "on conflict (tenant_id, key) do nothing";
        insert.Parameters.AddWithValue("@t", tenantId);
        insert.Parameters.AddWithValue("@k", key);
        insert.Parameters.AddWithValue("@v", json);
        await insert.ExecuteNonQueryAsync();

        await tx.CommitAsync();
    }

    private static async Task<int> CountAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string sql, Guid? tenantId = null)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        if (tenantId.HasValue)
        {
            cmd.Parameters.AddWithValue("@t", tenantId.Value);
        }
        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(result);
    }

    private static async Task<string> ScalarTextAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string sql, Guid tenantId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@t", tenantId);
        var result = await cmd.ExecuteScalarAsync();
        return result?.ToString() ?? string.Empty;
    }
}

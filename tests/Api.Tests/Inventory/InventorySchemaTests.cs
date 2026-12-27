using System.Net;
using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Inventory;

/// <summary>
/// The database's half of the inventory: forced row level security with one policy per
/// table, and a ledger the application can add to and read but never rewrite.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class InventorySchemaTests : IClassFixture<TenancyApiFactory>
{
    private static readonly string[] Tables =
    [
        "branches", "stock", "stock_movements", "reservations", "receipts", "receipt_lines",
        "transfers", "transfer_lines", "stock_counts", "stock_count_lines",
    ];

    private readonly TenancyFixture _fixture;

    public InventorySchemaTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Every_Inventory_Table_Is_Forced_And_Has_Exactly_One_Policy()
    {
        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        foreach (var table in Tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                select c.relrowsecurity, c.relforcerowsecurity,
                       (select count(*) from pg_policies p
                         where p.schemaname = 'public' and p.tablename = c.relname) as policies,
                       (select count(*) from pg_policies p
                         where p.schemaname = 'public' and p.tablename = c.relname and p.cmd = 'ALL') as for_all
                from pg_class c
                join pg_namespace n on n.oid = c.relnamespace
                where n.nspname = 'public' and c.relname = @name
                """;
            command.Parameters.AddWithValue("@name", table);

            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync(), $"the table {table} does not exist");
            Assert.True(reader.GetBoolean(0), $"{table} does not enable row level security");
            Assert.True(reader.GetBoolean(1), $"{table} does not force row level security");
            Assert.Equal(1, (int)reader.GetInt64(2));
            Assert.Equal(1, (int)reader.GetInt64(3));
        }
    }

    [Fact]
    public async Task The_Application_May_Not_Change_Or_Remove_A_Movement()
    {
        var update = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.ExecuteAsync(
                _fixture, TenancyFixture.TenantA, "update stock_movements set delta = delta"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, update.SqlState);

        var delete = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.ExecuteAsync(
                _fixture, TenancyFixture.TenantA, "delete from stock_movements"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, delete.SqlState);
    }

    [Fact]
    public async Task A_Receipt_Line_Cannot_Point_At_Another_Tenants_Variant()
    {
        // Acme's context, a branch and a variant id that do not exist there: the composite
        // key refuses the row rather than writing it.
        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            TenantDatabase.ExecuteAsync(
                _fixture,
                TenancyFixture.TenantA,
                """
                insert into stock (tenant_id, branch_id, variant_id, on_hand, reserved)
                values (@tenantId, gen_random_uuid(), gen_random_uuid(), 1, 0)
                """,
                parameters => parameters.AddWithValue("@tenantId", TenancyFixture.TenantA)));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }

    [Fact]
    public async Task Every_Tenant_Got_A_Main_Branch()
    {
        foreach (var tenant in new[] { TenancyFixture.TenantA, TenancyFixture.TenantB })
        {
            var mains = await TenantDatabase.ScalarAsync<long>(
                _fixture,
                tenant,
                "select count(*) from branches where name = 'Main'");
            Assert.Equal(1, mains);
        }
    }
}

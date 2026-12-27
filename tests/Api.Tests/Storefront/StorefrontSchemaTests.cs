using Bdaey.Api.Tests.Identity;
using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Storefront;

/// <summary>
/// The database's half of the storefront: forced row level security with one policy per
/// table, an event log the application can only add to, and no way to delete an order.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class StorefrontSchemaTests
{
    private static readonly string[] Tables =
    [
        "store_profile", "home_sections", "home_section_items", "shipping_zones", "customers",
        "blocked_phones", "orders", "order_items", "order_events", "tenant_counters",
    ];

    private readonly TenancyFixture _fixture;

    public StorefrontSchemaTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Every_Storefront_Table_Is_Forced_And_Has_Exactly_One_Policy()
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
    public async Task The_Application_May_Not_Delete_An_Order_Or_Rewrite_Its_History()
    {
        foreach (var sql in new[] { "delete from orders", "update order_events set kind = kind", "delete from order_events" })
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                TenantDatabase.ExecuteAsync(_fixture, TenancyFixture.TenantA, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        }
    }
}

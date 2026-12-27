using Bdaey.Api.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The part of a migration the ordinary fixture cannot reach: a database that already has
/// rows. The shared fixture is empty when it migrates, so this test builds its own
/// container, migrates it to the previous migration, writes the rows the old schema
/// allowed, and only then applies the new one.
/// </summary>
public sealed class UserRoleBackfillTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261226193537_AddIdentityUsersAndSessions";

    private const string RolesScriptPath = "docker/postgres/init/01-roles.sh";

    private const string OwnerPassword = "bdaey_owner_test";

    private const string AppPassword = "bdaey_app_test";

    private const string PlatformPassword = "bdaey_platform_test";

    private static readonly Guid TenantId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static readonly Guid StaffUserId = Guid.Parse("d0000000-0000-0000-0000-0000000000d1");

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .WithDatabase("bdaey")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private string OwnerConnectionString { get; set; } = string.Empty;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        OwnerConnectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Username = "bdaey_owner",
            Password = OwnerPassword,
        }.ConnectionString;

        await CreateRolesAsync();

        // The schema as it was before this station, then a shop that already has an
        // account on it.
        await using (var context = NewContext())
        {
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        await SeedOldShopAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();

    [Fact]
    public async Task An_Existing_Staff_Account_Becomes_A_Cashier_And_Keeps_Its_Access()
    {
        // The migration that this station adds.
        await using (var context = NewContext())
        {
            await context.Database.MigrateAsync();
        }

        Assert.Equal("cashier", await ReadRoleAsync(StaffUserId));

        // The new list is enforced from now on, and the old value is gone.
        var rejected = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertUserAsync("second@shop.test", "staff"));
        Assert.Equal("23514", rejected.SqlState);

        Assert.Equal(1L, await CountAsync("select count(*) from users where role = 'cashier'"));

        // The backfill lifted FORCE row level security for its own statement; the table
        // must still be protected afterwards.
        Assert.True(await ScalarAsync<bool>(
            "select relforcerowsecurity from pg_class where oid = 'users'::regclass"));
        Assert.True(await ScalarAsync<bool>(
            "select relrowsecurity from pg_class where oid = 'users'::regclass"));

        // And the trail table arrived with its own policy and no way for the app to
        // rewrite it.
        Assert.True(await ScalarAsync<bool>(
            "select relforcerowsecurity from pg_class where oid = 'audit_logs'::regclass"));
        Assert.Equal(
            "audit_logs_isolation",
            await ScalarAsync<string>(
                "select policyname from pg_policies where tablename = 'audit_logs'"));
    }

    private AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(OwnerConnectionString)
            .Options);

    /// <summary>A tenant and one account with the role the old schema allowed.</summary>
    private async Task SeedOldShopAsync()
    {
        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await ExecuteAsync(connection, transaction, $"""
            insert into tenants (id, name, status) values ('{TenantId}', 'Old Shop', 'active')
            """);

        await SetTenantAsync(connection, transaction);

        await ExecuteAsync(connection, transaction, $"""
            insert into users (tenant_id, id, email, password_hash, role, is_active)
            values ('{TenantId}', '{StaffUserId}', 'staff@shop.test', 'hash', 'staff', true)
            """);

        await transaction.CommitAsync();
    }

    private Task InsertUserAsync(string email, string role) =>
        WithTenantAsync(async (connection, transaction) =>
        {
            await ExecuteAsync(connection, transaction, $"""
                insert into users (tenant_id, id, email, password_hash, role, is_active)
                values ('{TenantId}', gen_random_uuid(), '{email}', 'hash', '{role}', true)
                """);
        });

    private Task<string> ReadRoleAsync(Guid userId) =>
        ScalarAsync<string>($"select role from users where id = '{userId}'");

    private async Task<long> CountAsync(string sql) => await ScalarAsync<long>(sql);

    private Task WithTenantAsync(Func<NpgsqlConnection, NpgsqlTransaction, Task> body) =>
        WithTransactionAsync(body);

    private async Task WithTransactionAsync(Func<NpgsqlConnection, NpgsqlTransaction, Task> body)
    {
        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await SetTenantAsync(connection, transaction);
        await body(connection, transaction);
        await transaction.CommitAsync();
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
        command.Parameters.AddWithValue("@tenantId", TenantId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Runs one statement as the owner with the tenant context set, and reads one value.</summary>
    private async Task<T> ScalarAsync<T>(string sql)
    {
        T result = default!;

        await WithTenantAsync(async (connection, transaction) =>
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            var value = await command.ExecuteScalarAsync();
            result = value is null or DBNull ? default! : (T)value;
        });

        return result;
    }

    private async Task CreateRolesAsync()
    {
        var script = Path.Combine(AppContext.BaseDirectory, RolesScriptPath);
        Assert.True(File.Exists(script), $"The role script was not copied to the test output: {script}");

        await _container.CopyAsync(script, "/tmp");
        var result = await _container.ExecAsync(
        [
            "bash",
            "-c",
            $"BDAEY_OWNER_PASSWORD={OwnerPassword} BDAEY_APP_PASSWORD={AppPassword} " +
            $"BDAEY_PLATFORM_PASSWORD={PlatformPassword} " +
            "POSTGRES_USER=postgres POSTGRES_DB=bdaey bash /tmp/01-roles.sh",
        ]);

        Assert.True(result.ExitCode == 0, $"01-roles.sh failed: {result.Stdout} {result.Stderr}");
    }
}

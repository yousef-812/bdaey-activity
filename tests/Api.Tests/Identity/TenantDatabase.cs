using Bdaey.Api.Tests.Tenancy;
using Npgsql;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// Runs SQL as bdaey_app inside one tenant's transaction, the way a request does: the
/// tenant context is set and row level security applies, so a test cannot accidentally
/// read or write across tenants either.
/// </summary>
internal static class TenantDatabase
{
    public static async Task WithTransactionAsync(
        TenancyFixture fixture,
        Guid tenantId,
        Func<NpgsqlConnection, NpgsqlTransaction, Task> body)
    {
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var setContext = connection.CreateCommand())
        {
            setContext.Transaction = transaction;
            setContext.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            setContext.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await setContext.ExecuteNonQueryAsync();
        }

        await body(connection, transaction);
        await transaction.CommitAsync();
    }

    public static Task ExecuteAsync(
        TenancyFixture fixture,
        Guid tenantId,
        string sql,
        Action<NpgsqlParameterCollection>? bind = null) =>
        WithTransactionAsync(fixture, tenantId, async (connection, transaction) =>
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            bind?.Invoke(command.Parameters);
            await command.ExecuteNonQueryAsync();
        });

    public static async Task<T> ScalarAsync<T>(
        TenancyFixture fixture,
        Guid tenantId,
        string sql,
        Action<NpgsqlParameterCollection>? bind = null)
    {
        T result = default!;

        await WithTransactionAsync(fixture, tenantId, async (connection, transaction) =>
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            bind?.Invoke(command.Parameters);

            var value = await command.ExecuteScalarAsync();
            result = value is null or DBNull ? default! : (T)value;
        });

        return result;
    }
}

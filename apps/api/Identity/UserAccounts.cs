using Npgsql;

namespace Bdaey.Api.Identity;

/// <summary>
/// Account changes that span users and sessions.
///
/// Deactivating a user has to end their access twice over: is_active is checked on
/// every request, so the next request fails, and their session rows are deleted in
/// the same transaction so nothing is left to present. It takes the caller's
/// connection and transaction so it runs inside the request's tenant context
/// (app.tenant_id set, row level security applied); the admin endpoint in a later
/// station calls it with the request's tenant connection.
/// </summary>
public static class UserAccounts
{
    public static async Task DeactivateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await using (var deactivate = connection.CreateCommand())
        {
            deactivate.Transaction = transaction;
            deactivate.CommandText = """
                update users
                set is_active = false
                where tenant_id = @tenantId and id = @userId
                """;
            deactivate.Parameters.AddWithValue("@tenantId", tenantId);
            deactivate.Parameters.AddWithValue("@userId", userId);

            if (await deactivate.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new InvalidOperationException(
                    $"No user '{userId}' in tenant '{tenantId}' to deactivate.");
            }
        }

        await using (var deleteSessions = connection.CreateCommand())
        {
            deleteSessions.Transaction = transaction;
            deleteSessions.CommandText = """
                delete from sessions
                where tenant_id = @tenantId and user_id = @userId
                """;
            deleteSessions.Parameters.AddWithValue("@tenantId", tenantId);
            deleteSessions.Parameters.AddWithValue("@userId", userId);
            await deleteSessions.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}

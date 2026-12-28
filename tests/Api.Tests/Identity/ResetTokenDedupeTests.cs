using Bdaey.Api.Tests.Tenancy;
using Npgsql;
using Xunit;

namespace Bdaey.Api.Tests.Identity;

/// <summary>
/// The reset-link migration spends the older live tokens before it creates the partial unique
/// index, so a database that already has two live tokens for one user migrates instead of
/// failing. The table is under FORCE row level security, which applies to the owner running the
/// migration too, so the statement does its work one tenant at a time with that tenant's
/// context set.
///
/// This runs that statement against the real table, with duplicates seeded and the index out of
/// the way, then puts the index back. It is the statement the migration carries, copied here
/// because a migration that has already run cannot be run again; if the two ever diverge, this
/// stops being evidence for the migration and the copy has to move.
/// </summary>
[Collection(TenancyCollection.Name)]
public sealed class ResetTokenDedupeTests : IClassFixture<TenancyFixture>
{
    private const string Dedupe = """
        DO $$
        DECLARE t uuid;
        BEGIN
          FOR t IN SELECT id FROM tenants LOOP
            PERFORM set_config('app.tenant_id', t::text, true);
            UPDATE password_reset_tokens p
            SET used_at = now()
            WHERE p.used_at IS NULL
              AND p.id <> (
                SELECT q.id FROM password_reset_tokens q
                WHERE q.tenant_id = p.tenant_id
                  AND q.user_id = p.user_id
                  AND q.used_at IS NULL
                ORDER BY q.created_at DESC, q.id DESC
                LIMIT 1);
          END LOOP;
        END
        $$;
        """;

    private readonly TenancyFixture _fixture;

    public ResetTokenDedupeTests(TenancyFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task The_Statement_Keeps_The_Newest_Token_And_Spends_The_Rest()
    {
        var userId = TenancyFixture.AcmeOrdersId;

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();

        // The index has to be out of the way before the duplicates go in: it is what refuses a
        // second live token, and the migration sees a database from before it existed.
        await using (var drop = connection.CreateCommand())
        {
            drop.CommandText = "drop index if exists ix_password_reset_tokens_tenant_id_user_id";
            await drop.ExecuteNonQueryAsync();
        }

        try
        {
            var newestHash = await SeedThreeLiveTokensAsync(userId);
            await using (var dedupe = connection.CreateCommand())
            {
                dedupe.CommandText = Dedupe;
                await dedupe.ExecuteNonQueryAsync();
            }

            // Exactly one live token is left, and it is the one that was created last.
            var (live, surviving) = await LiveTokensAsync(connection, userId);
            Assert.Equal(1, live);
            Assert.Equal(Convert.ToHexString(newestHash).ToLowerInvariant(), surviving);
        }
        finally
        {
            await using var recreate = connection.CreateCommand();
            recreate.CommandText = """
                create unique index if not exists ix_password_reset_tokens_tenant_id_user_id
                on password_reset_tokens (tenant_id, user_id) where used_at is null
                """;
            await recreate.ExecuteNonQueryAsync();
        }
    }

    /// <summary>
    /// Three live tokens for one user, a day apart, written with the tenant's context set
    /// because the table is under FORCE row level security. Returns the newest token's hash.
    /// </summary>
    private async Task<byte[]> SeedThreeLiveTokensAsync(Guid userId)
    {
        byte[] newest = [];

        await using var connection = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var context = connection.CreateCommand())
        {
            context.Transaction = transaction;
            context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            context.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await context.ExecuteNonQueryAsync();
        }

        await using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText =
                "update password_reset_tokens set used_at = now() where tenant_id = @tenantId and user_id = @userId and used_at is null";
            clear.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
            clear.Parameters.AddWithValue("@userId", userId);
            await clear.ExecuteNonQueryAsync();
        }

        for (var day = 3; day >= 1; day--)
        {
            var hash = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            if (day == 1)
            {
                newest = hash;
            }

            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                insert into password_reset_tokens
                    (tenant_id, user_id, token_hash, created_by_platform, created_at, expires_at)
                values (@tenantId, @userId, @hash, false,
                        now() - make_interval(days => @days), now() - make_interval(days => @days) + interval '1 day')
                """;
            insert.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
            insert.Parameters.AddWithValue("@userId", userId);
            insert.Parameters.AddWithValue("@hash", hash);
            insert.Parameters.AddWithValue("@days", day);
            await insert.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return newest;
    }

    private static async Task<(int Live, string? Surviving)> LiveTokensAsync(
        NpgsqlConnection connection, Guid userId)
    {
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var context = connection.CreateCommand())
        {
            context.Transaction = transaction;
            context.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            context.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA.ToString());
            await context.ExecuteNonQueryAsync();
        }

        await using var read = connection.CreateCommand();
        read.Transaction = transaction;
        // The survivor has to be the newest, not the largest hash: the statement orders by
        // created_at and keeps the first.
        read.CommandText = """
            select
                (select count(*) from password_reset_tokens
                 where tenant_id = @tenantId and user_id = @userId and used_at is null),
                (select encode(token_hash, 'hex') from password_reset_tokens
                 where tenant_id = @tenantId and user_id = @userId and used_at is null
                 order by created_at desc, id desc
                 limit 1)
            """;
        read.Parameters.AddWithValue("@tenantId", TenancyFixture.TenantA);
        read.Parameters.AddWithValue("@userId", userId);

        await using var reader = await read.ExecuteReaderAsync();
        await reader.ReadAsync();
        var live = reader.GetInt64(0);
        var surviving = reader.IsDBNull(1) ? null : reader.GetString(1);
        await reader.DisposeAsync();
        await transaction.CommitAsync();
        return ((int)live, surviving);
    }
}

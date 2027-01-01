using System.Text.Json.Nodes;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Leaving;

/// <summary>
/// Leaving: the shop downloading what it owns, and the shop asking us to delete it.
///
/// The export reads the shop's own tables through <see cref="TenantDb"/>, so row level security
/// is what decides whose rows come back - the tenant is the one the host resolved, and there is
/// no parameter anywhere that could name another shop. The request is a platform row, because
/// the platform is who acts on it; it carries the tenant id so the shop can see its own, and it
/// is written on the platform connection the way the shop's own account reads its invoices.
///
/// Nothing in this file deletes anything.
/// </summary>
public sealed class LeavingStore
{
    /// <summary>
    /// The tables a shop takes with it, and the columns that are its own. `users` is written out
    /// column by column because a password hash and a session token are not the shop's data to
    /// carry away; everything else is the row as it stands.
    /// </summary>
    private static readonly (string Name, string Query)[] Exported =
    [
        ("tenant_settings", "select * from tenant_settings"),
        ("users", "select id, email, role, display_name, is_active, created_at from users"),
        ("branches", "select * from branches"),
        ("categories", "select * from categories"),
        ("products", "select * from products"),
        ("product_options", "select * from product_options"),
        ("product_option_values", "select * from product_option_values"),
        ("variants", "select * from variants"),
        ("variant_option_values", "select * from variant_option_values"),
        ("variant_costs", "select * from variant_costs"),
        ("product_images", "select * from product_images"),
        ("stock", "select * from stock"),
        ("stock_movements", "select * from stock_movements"),
        ("orders", "select * from orders"),
        ("order_items", "select * from order_items"),
        ("order_events", "select * from order_events"),
        ("customers", "select * from customers"),
        ("store_profile", "select * from store_profile"),
        ("shipping_zones", "select * from shipping_zones"),
        ("page_nodes", "select * from page_nodes"),
        ("home_sections", "select * from home_sections"),
        ("home_section_items", "select * from home_section_items"),
        ("sales_ledger", "select * from sales_ledger"),
    ];

    private readonly TenantDb _db;
    private readonly ITenantContext _tenant;
    private readonly IConfiguration _configuration;

    public LeavingStore(TenantDb db, ITenantContext tenant, IConfiguration configuration)
    {
        _db = db;
        _tenant = tenant;
        _configuration = configuration;
    }

    /// <summary>
    /// The shop's data as one JSON document. Every query runs in the request's tenant, inside
    /// one short READ ONLY transaction, so the file is a snapshot of one moment rather than a
    /// document assembled across a shop that is being used while it downloads.
    /// </summary>
    public Task<byte[]> ExportAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var document = new JsonObject
                {
                    ["exportedAt"] = DateTime.UtcNow.ToString("O"),
                    ["shop"] = new JsonObject
                    {
                        ["id"] = _tenant.TenantId.ToString(),
                        ["name"] = await ScalarAsync(connection, transaction, "select name from tenants where id = @id", ct),
                        ["createdAt"] = await ScalarAsync(connection, transaction, "select created_at::text from tenants where id = @id", ct),
                        // The tenant from the transaction's own setting, not a parameter: this
                        // query goes through JsonAsync, which binds none, and a bare @id would
                        // reach PostgreSQL as the absolute-value operator over a column named id.
                        ["domains"] = await JsonAsync(
                            connection,
                            transaction,
                            "select host from domains where tenant_id = current_setting('app.tenant_id')::uuid",
                            ct),
                    },
                };

                foreach (var (name, query) in Exported)
                {
                    document[name] = await JsonAsync(connection, transaction, query, ct);
                }

                return System.Text.Encoding.UTF8.GetBytes(document.ToJsonString());
            },
            cancellationToken);

    /// <summary>
    /// Records that the shop wants to leave. Asking twice is not two requests: the partial
    /// unique index on pending rows means the second call answers with the one already there,
    /// which is what the shop's screen shows either way.
    /// </summary>
    public async Task<DeletionRequestView> RequestAsync(
        Guid? requestedBy, string? reason, CancellationToken cancellationToken)
    {
        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmed is { Length: > 500 })
        {
            trimmed = trimmed[..500];
        }

        return await OnPlatformAsync(
            async (connection, transaction, tenantId, ct) =>
            {
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        insert into deletion_requests (subject_tenant_id, requested_by, reason)
                        values (@tenantId, @requestedBy, @reason)
                        on conflict (subject_tenant_id) where status = 'pending' do nothing
                        """;
                    command.Parameters.AddWithValue("@tenantId", tenantId);
                    command.Parameters.AddWithValue("@requestedBy", (object?)requestedBy ?? DBNull.Value);
                    command.Parameters.AddWithValue("@reason", (object?)trimmed ?? DBNull.Value);
                    await command.ExecuteNonQueryAsync(ct);
                }

                return await ReadOwnAsync(connection, transaction, tenantId, ct)
                    ?? throw new InvalidOperationException("The deletion request was not stored.");
            },
            cancellationToken);
    }

    /// <summary>The shop's own pending request, if it has one.</summary>
    public Task<DeletionRequestView?> CurrentAsync(CancellationToken cancellationToken) =>
        OnPlatformAsync(
            (connection, transaction, tenantId, ct) => ReadOwnAsync(connection, transaction, tenantId, ct),
            cancellationToken);

    /// <summary>
    /// What the platform screen reads: every shop that has asked, newest first, with the shop's
    /// name and the state it is in, because a suspended shop asking to leave is a different
    /// conversation from a healthy one.
    /// </summary>
    public async Task<List<PendingDeletionView>> ListPendingAsync(
        int limit, int offset, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(PlatformConnectionString());
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            select d.id, d.subject_tenant_id, t.name, t.status, d.reason, d.created_at
            from deletion_requests d
            join tenants t on t.id = d.subject_tenant_id
            where d.status = 'pending'
            order by d.created_at desc, d.id desc
            limit @limit offset @offset
            """;
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 200));
        command.Parameters.AddWithValue("@offset", Math.Max(offset, 0));

        var rows = new List<PendingDeletionView>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new PendingDeletionView(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetDateTime(5)));
        }

        return rows;
    }

    private static async Task<DeletionRequestView?> ReadOwnAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, status, reason, created_at
            from deletion_requests
            where subject_tenant_id = @tenantId and status = 'pending'
            """;
        command.Parameters.AddWithValue("@tenantId", tenantId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new DeletionRequestView(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetDateTime(3));
    }

    /// <summary>One short transaction on the platform connection, with the request's tenant.</summary>
    private async Task<T> OnPlatformAsync<T>(
        Func<NpgsqlConnection, NpgsqlTransaction, Guid, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenant.TenantId;

        await using var connection = new NpgsqlConnection(PlatformConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (NpgsqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var scope = connection.CreateCommand())
        {
            scope.Transaction = transaction;
            scope.CommandText = "select set_config('app.tenant_id', @tenantId, true)";
            scope.Parameters.AddWithValue("@tenantId", tenantId.ToString());
            await scope.ExecuteNonQueryAsync(cancellationToken);
        }

        var result = await work(connection, transaction, tenantId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private string PlatformConnectionString() =>
        _configuration.GetConnectionString("Platform")
        ?? throw new InvalidOperationException("Connection string 'Platform' is not configured.");

    private async Task<JsonNode?> ScalarAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", _tenant.TenantId);

        var value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? null : JsonValue.Create(value.ToString());
    }

    /// <summary>Rows as a JSON array, built by PostgreSQL: the column list is the query's.</summary>
    private static async Task<JsonNode?> JsonAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"select coalesce(json_agg(row_to_json(t)), '[]'::json)::text from ({sql}) t";

        var value = await command.ExecuteScalarAsync(ct);
        return value is string json ? JsonNode.Parse(json) : new JsonArray();
    }
}

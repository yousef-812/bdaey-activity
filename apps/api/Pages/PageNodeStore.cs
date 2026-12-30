using System.Text.Json;
using Bdaey.Api.Identity;
using Bdaey.Api.Storefront;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Pages;

/// <summary>One node of a page, as the editor and the renderer see it.</summary>
public sealed record PageNodeView(
    Guid Id,
    Guid? ParentId,
    string Kind,
    string Type,
    int Sort,
    bool Enabled,
    string Settings);

/// <summary>A whole page: every node of it, flat, ordered by parent then sort.</summary>
public sealed record PageTreeView(string Page, IReadOnlyList<PageNodeView> Nodes);

/// <summary>
/// A node as the editor sends it back. The id is always the caller's, including for a node
/// created a moment ago, because a child has to name its parent before the parent exists in
/// the database: the tree is written in one transaction, not one request per node.
/// </summary>
public sealed record PageNodeInput(
    Guid Id,
    Guid? ParentId,
    string Kind,
    string Type,
    int Sort,
    bool Enabled,
    JsonElement? Settings);

/// <summary>
/// Reads and replaces a page's tree. A page is replaced whole: the editor holds the tree it
/// is editing, and saving it is one statement set in one transaction, so a half-saved
/// arrangement can never be rendered to a customer.
/// </summary>
public sealed class PageNodeStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TenantDb _db;

    private readonly TenantSession _session;

    public PageNodeStore(TenantDb db, TenantSession session)
    {
        _db = db;
        _session = session;
    }

    public Task<PageTreeView> ReadAsync(string page, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var nodes = new List<PageNodeView>();

                await using var command = new NpgsqlCommand(
                    """
                    SELECT id, parent_id, kind, type, sort, enabled, settings::text
                    FROM page_nodes
                    WHERE page = @page
                    ORDER BY parent_id NULLS FIRST, sort, created_at
                    """,
                    connection,
                    transaction);
                command.Parameters.AddWithValue("page", page);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    nodes.Add(new PageNodeView(
                        reader.GetGuid(0),
                        reader.IsDBNull(1) ? null : reader.GetGuid(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetInt32(4),
                        reader.GetBoolean(5),
                        reader.GetString(6)));
                }

                return new PageTreeView(page, nodes);
            },
            cancellationToken);

    /// <summary>
    /// Replaces the page's tree with the one sent. Every refusal is returned before anything
    /// is written, so a tree that breaks one rule leaves the saved page untouched.
    /// </summary>
    public Task<StoreResult<PageTreeView>> ReplaceAsync(
        string page,
        IReadOnlyList<PageNodeInput> nodes,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        var refusals = PageNodeRules.Validate(page, nodes);
        if (refusals.Count > 0)
        {
            return Task.FromResult(StoreResult<PageTreeView>.Rejected(string.Join(" ", refusals)));
        }

        return _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using (var clear = new NpgsqlCommand(
                    "DELETE FROM page_nodes WHERE page = @page",
                    connection,
                    transaction))
                {
                    clear.Parameters.AddWithValue("page", page);
                    await clear.ExecuteNonQueryAsync(ct);
                }

                // Parents before children, so the self foreign key is satisfied as each row lands.
                foreach (var node in PageNodeRules.InParentOrder(nodes))
                {
                    await using var insert = new NpgsqlCommand(
                        """
                        INSERT INTO page_nodes
                            (tenant_id, id, page, parent_id, kind, type, sort, enabled, settings, created_at)
                        VALUES
                            (current_setting('app.tenant_id', true)::uuid, @id, @page, @parentId, @kind,
                             @type, @sort, @enabled, @settings::jsonb, now())
                        """,
                        connection,
                        transaction);
                    insert.Parameters.AddWithValue("id", node.Id);
                    insert.Parameters.AddWithValue("page", page);
                    insert.Parameters.AddWithValue("parentId", (object?)node.ParentId ?? DBNull.Value);
                    insert.Parameters.AddWithValue("kind", node.Kind);
                    insert.Parameters.AddWithValue("type", node.Type);
                    insert.Parameters.AddWithValue("sort", node.Sort);
                    insert.Parameters.AddWithValue("enabled", node.Enabled);
                    insert.Parameters.AddWithValue(
                        "settings",
                        node.Settings is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } settings
                            ? settings.GetRawText()
                            : "{}");
                    await insert.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, page, nodes.Count, actorUserId, ct);

                return StoreResult<PageTreeView>.Ok(
                    new PageTreeView(page, nodes
                        .OrderBy(n => n.ParentId is null ? 0 : 1)
                        .ThenBy(n => n.Sort)
                        .Select(n => new PageNodeView(
                            n.Id,
                            n.ParentId,
                            n.Kind,
                            n.Type,
                            n.Sort,
                            n.Enabled,
                            n.Settings is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } s
                                ? s.GetRawText()
                                : "{}"))
                        .ToList()));
            },
            cancellationToken);
    }

    /// <summary>
    /// The trail records that a page was replaced and how many nodes it now holds, in the same
    /// transaction as the tree itself: a saved page with no audit row would be a page nobody
    /// can account for.
    /// </summary>
    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string page,
        int nodeCount,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
            values (@tenantId, @actorUserId, @action, @targetType, @targetId, @details::jsonb)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@actorUserId", actorUserId);
        command.Parameters.AddWithValue("@action", AuditActions.StorePageUpdated);
        command.Parameters.AddWithValue("@targetType", AuditTargets.Store);
        command.Parameters.AddWithValue("@targetId", _session.TenantId);
        command.Parameters.AddWithValue(
            "@details",
            JsonSerializer.Serialize(new { page, nodes = nodeCount }, Json));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>The rules a page tree has to meet before it is saved.</summary>
public static class PageNodeRules
{
    /// <summary>A page holds this many nodes at most; a tree larger than this is a mistake, not a design.</summary>
    public const int MaxNodes = 500;

    public static List<string> Validate(string page, IReadOnlyList<PageNodeInput> nodes)
    {
        var refusals = new List<string>();

        if (!PageNames.All.Contains(page, StringComparer.Ordinal))
        {
            refusals.Add($"'{page}' is not a page this builder builds.");
            return refusals;
        }

        if (nodes.Count > MaxNodes)
        {
            refusals.Add($"A page holds at most {MaxNodes} nodes.");
        }

        var byId = new Dictionary<Guid, PageNodeInput>();
        foreach (var node in nodes)
        {
            if (node.Id == Guid.Empty)
            {
                refusals.Add("Every node needs an id.");
                continue;
            }

            if (!byId.TryAdd(node.Id, node))
            {
                refusals.Add($"Two nodes share the id {node.Id}.");
            }

            if (node.Kind is not (PageNodeKinds.Container or PageNodeKinds.Component))
            {
                refusals.Add($"'{node.Kind}' is not a node kind.");
            }

            if (string.IsNullOrWhiteSpace(node.Type) || node.Type.Length > 64)
            {
                refusals.Add("Every node needs a type of at most 64 characters.");
            }

            if (node.Sort < 0)
            {
                refusals.Add("Order within a parent starts at zero.");
            }

            if (node.Settings is { } settings &&
                settings.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined))
            {
                refusals.Add("A node's settings have to be an object.");
            }
        }

        if (refusals.Count > 0)
        {
            return refusals;
        }

        foreach (var node in nodes)
        {
            if (node.ParentId is not { } parentId)
            {
                continue;
            }

            if (!byId.ContainsKey(parentId))
            {
                refusals.Add($"A node names a parent that is not in the tree: {parentId}.");
                continue;
            }

            if (parentId == node.Id)
            {
                refusals.Add("A node cannot be its own parent.");
            }
        }

        if (refusals.Count == 0 && HasCycle(nodes, byId))
        {
            refusals.Add("A node is its own ancestor.");
        }

        return refusals;
    }

    /// <summary>Parents first, children after them, each level in its own order.</summary>
    public static IEnumerable<PageNodeInput> InParentOrder(IReadOnlyList<PageNodeInput> nodes)
    {
        var remaining = nodes.OrderBy(n => n.Sort).ToList();
        var written = new HashSet<Guid>();
        var ordered = new List<PageNodeInput>();

        while (remaining.Count > 0)
        {
            var ready = remaining
                .Where(n => n.ParentId is not { } parentId || written.Contains(parentId))
                .ToList();

            if (ready.Count == 0)
            {
                // Unreachable once Validate has refused a cycle; kept so a future caller cannot hang.
                break;
            }

            foreach (var node in ready)
            {
                ordered.Add(node);
                written.Add(node.Id);
                remaining.Remove(node);
            }
        }

        return ordered;
    }

    private static bool HasCycle(IReadOnlyList<PageNodeInput> nodes, IReadOnlyDictionary<Guid, PageNodeInput> byId)
    {
        foreach (var node in nodes)
        {
            var seen = new HashSet<Guid> { node.Id };
            var cursor = node.ParentId;

            while (cursor is { } parentId && byId.TryGetValue(parentId, out var parent))
            {
                if (!seen.Add(parentId))
                {
                    return true;
                }

                cursor = parent.ParentId;
            }
        }

        return false;
    }
}

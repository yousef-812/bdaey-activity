using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Catalog;
using Bdaey.Api.Identity;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Inventory;

/// <summary>
/// The one writer of stock.
///
/// Every change goes through this class, and every change writes two things in one
/// transaction: the balance, and the movement that explains it. Nothing else in the build
/// touches `stock`, so `on_hand` can never drift from the sum of its movements.
///
/// Two habits keep concurrent tills honest. A take is a conditional UPDATE - "subtract, but
/// only if what is left is still enough" - so two tills racing for the last unit cannot both
/// win, and no read-then-write window exists for them to lose in. A document with several
/// lines locks its stock rows in variant id order first, so two documents with opposite line
/// orders cannot deadlock each other.
/// </summary>
public sealed class InventoryService
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;

    public InventoryService(TenantSession session, TenantDb db)
    {
        _session = session;
        _db = db;
    }

    // ---- branches ----

    public Task<InventoryResult<BranchRecord>> CreateBranchAsync(
        BranchInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var name = CatalogRules.Trimmed(input.Name);
                if (name is null || name.Length > InventoryRules.MaxBranchNameLength)
                {
                    return InventoryResult<BranchRecord>.Rejected("name is required, and at most 120 characters");
                }

                if (input.SafetyReserve is < 0)
                {
                    return InventoryResult<BranchRecord>.Rejected("safetyReserve must not be negative");
                }

                if (await NameTakenAsync(connection, transaction, name, null, ct))
                {
                    return InventoryResult<BranchRecord>.Conflict("a branch with that name already exists");
                }

                var id = Guid.NewGuid();
                var isOnline = input.IsOnline ?? false;

                // The branch allowance is the plan's, not the shop's: the number of offline
                // branches the platform granted, or the two that come with the base
                // subscription when there is no grant row at all. A shop that has used its
                // allowance is refused here rather than quietly billed for another branch.
                if (!isOnline)
                {
                    var granted = await OfflineBranchAllowanceAsync(connection, transaction, ct);
                    var inUse = await OfflineBranchCountAsync(connection, transaction, ct);
                    if (inUse >= granted)
                    {
                        return InventoryResult<BranchRecord>.Limited(
                            granted, $"the plan allows {granted} offline branches and {inUse} are in use");
                    }
                }

                if (isOnline)
                {
                    await ClearOnlineAsync(connection, transaction, id, ct);
                }

                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into branches (tenant_id, id, name, is_active, is_online, safety_reserve)
                        values (@tenantId, @id, @name, @isActive, @isOnline, @safetyReserve)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", id);
                    insert.Parameters.AddWithValue("@name", name);
                    insert.Parameters.AddWithValue("@isActive", input.IsActive ?? true);
                    insert.Parameters.AddWithValue("@isOnline", isOnline);
                    insert.Parameters.AddWithValue("@safetyReserve", input.SafetyReserve ?? 1);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.BranchCreated, AuditTargets.Branch, id,
                    new { name, isOnline }, ct);

                var created = await LoadBranchAsync(connection, transaction, id, ct);
                return InventoryResult<BranchRecord>.Ok(created!);
            },
            cancellationToken);

    /// <summary>
    /// How many offline branches this shop may have: the granted quantity when the platform has
    /// granted one, and the included allowance when it has not, so a missing row never means
    /// unlimited.
    /// </summary>
    private async Task<int> OfflineBranchAllowanceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select quantity from entitlements
            where tenant_id = @tenant and service_code = @service and state = 'granted' and (expires_at is null or expires_at > now())
            """;
        command.Parameters.AddWithValue("@tenant", _session.TenantId);
        command.Parameters.AddWithValue("@service", Billing.ServiceCodes.Branches);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is int quantity ? quantity : Billing.BillingRules.IncludedOfflineBranches;
    }

    /// <summary>
    /// The offline branches that exist and can hold stock. A branch that was deactivated is not
    /// using an allowance: the shop has stopped working through it.
    /// </summary>
    private async Task<int> OfflineBranchCountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select count(*) from branches
            where tenant_id = @tenant and is_online = false and is_active
            """;
        command.Parameters.AddWithValue("@tenant", _session.TenantId);

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is long count ? (int)count : 0;
    }

    public Task<InventoryResult<BranchRecord>> UpdateBranchAsync(
        Guid id,
        BranchInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var current = await LoadBranchAsync(connection, transaction, id, ct);
                if (current is null)
                {
                    return InventoryResult<BranchRecord>.NotFound("no such branch");
                }

                var name = CatalogRules.Trimmed(input.Name) ?? current.Name;
                if (name.Length > InventoryRules.MaxBranchNameLength)
                {
                    return InventoryResult<BranchRecord>.Rejected("name must be at most 120 characters");
                }

                if (input.SafetyReserve is < 0)
                {
                    return InventoryResult<BranchRecord>.Rejected("safetyReserve must not be negative");
                }

                if (await NameTakenAsync(connection, transaction, name, id, ct))
                {
                    return InventoryResult<BranchRecord>.Conflict("a branch with that name already exists");
                }

                if (input.IsOnline == true)
                {
                    await ClearOnlineAsync(connection, transaction, id, ct);
                }

                await using (var update = connection.CreateCommand())
                {
                    update.Transaction = transaction;
                    update.CommandText = """
                        update branches
                        set name = @name,
                            is_active = coalesce(@isActive, is_active),
                            is_online = coalesce(@isOnline, is_online),
                            safety_reserve = coalesce(@safetyReserve, safety_reserve)
                        where tenant_id = @tenantId and id = @id
                        """;
                    update.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    update.Parameters.AddWithValue("@id", id);
                    update.Parameters.AddWithValue("@name", name);
                    update.Parameters.AddWithValue("@isActive", (object?)input.IsActive ?? DBNull.Value);
                    update.Parameters.AddWithValue("@isOnline", (object?)input.IsOnline ?? DBNull.Value);
                    update.Parameters.AddWithValue("@safetyReserve", (object?)input.SafetyReserve ?? DBNull.Value);
                    await update.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.BranchUpdated, AuditTargets.Branch, id,
                    new { name }, ct);

                return InventoryResult<BranchRecord>.Ok((await LoadBranchAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    // ---- the primitives every document uses ----

    /// <summary>
    /// Takes stock out, or refuses. One statement, so two tills cannot both see "one left".
    /// Returns the new balance, or null when there is not enough unreserved stock.
    /// </summary>
    private async Task<int?> TakeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid branchId,
        Guid variantId,
        int quantity,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update stock
            set on_hand = on_hand - @quantity, updated_at = now()
            where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
              and on_hand - reserved >= @quantity
            returning on_hand
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@branchId", branchId);
        command.Parameters.AddWithValue("@variantId", variantId);
        command.Parameters.AddWithValue("@quantity", quantity);
        return await command.ExecuteScalarAsync(cancellationToken) as int?;
    }

    /// <summary>Adds stock, creating the row when the branch has never held this variant.</summary>
    private async Task<int> AddAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid branchId,
        Guid variantId,
        int quantity,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into stock (tenant_id, branch_id, variant_id, on_hand, reserved)
            values (@tenantId, @branchId, @variantId, @quantity, 0)
            on conflict (tenant_id, branch_id, variant_id)
            do update set on_hand = stock.on_hand + @quantity, updated_at = now()
            returning on_hand
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@branchId", branchId);
        command.Parameters.AddWithValue("@variantId", variantId);
        command.Parameters.AddWithValue("@quantity", quantity);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Locks the stock rows a multi-line document touches, in variant id order. Two
    /// documents with opposite line orders then queue in the same order and cannot deadlock.
    /// </summary>
    private async Task LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid branchId,
        IEnumerable<Guid> variantIds,
        CancellationToken cancellationToken)
    {
        var ids = variantIds.Distinct().OrderBy(id => id).ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select variant_id from stock
            where tenant_id = @tenantId and branch_id = @branchId and variant_id = any(@ids)
            order by variant_id
            for update
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@branchId", branchId);
        command.Parameters.AddWithValue("@ids", ids);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            // The lock is the point; the rows are read only to hold it.
        }
    }

    private async Task<long> WriteMovementAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid branchId,
        Guid variantId,
        int delta,
        string kind,
        string? refType,
        Guid? refId,
        decimal? unitCost,
        string? note,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into stock_movements
                (tenant_id, branch_id, variant_id, delta, kind, ref_type, ref_id, unit_cost, note, actor_user_id)
            values (@tenantId, @branchId, @variantId, @delta, @kind, @refType, @refId, @unitCost, @note, @actorUserId)
            returning id
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@branchId", branchId);
        command.Parameters.AddWithValue("@variantId", variantId);
        command.Parameters.AddWithValue("@delta", delta);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@refType", (object?)refType ?? DBNull.Value);
        command.Parameters.AddWithValue("@refId", (object?)refId ?? DBNull.Value);
        command.Parameters.AddWithValue("@unitCost", (object?)unitCost ?? DBNull.Value);
        command.Parameters.AddWithValue("@note", (object?)note ?? DBNull.Value);
        command.Parameters.AddWithValue("@actorUserId", actorUserId);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    // ---- receiving ----

    public Task<InventoryResult<ReceiptRecord>> ReceiveAsync(
        ReceiptInput input,
        string? idempotencyKey,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.BranchId is not { } branchId)
                {
                    return InventoryResult<ReceiptRecord>.Rejected("branchId is required");
                }

                var lines = input.Lines ?? [];
                if (lines.Count == 0 || lines.Count > InventoryRules.MaxLinesPerDocument)
                {
                    return InventoryResult<ReceiptRecord>.Rejected(
                        $"a receipt needs between 1 and {InventoryRules.MaxLinesPerDocument} lines");
                }

                if (await LoadBranchAsync(connection, transaction, branchId, ct) is null)
                {
                    return InventoryResult<ReceiptRecord>.NotFound("no such branch");
                }

                var checkedLines = new List<ReceiptLineInput>();
                foreach (var line in lines)
                {
                    if (line.VariantId is not { } variantId)
                    {
                        return InventoryResult<ReceiptRecord>.Rejected("every line needs a variantId");
                    }

                    if (InventoryRules.CheckQuantity(line.Quantity) is { } problem)
                    {
                        return InventoryResult<ReceiptRecord>.Rejected(problem);
                    }

                    if (line.UnitCost is < 0)
                    {
                        return InventoryResult<ReceiptRecord>.Rejected("unitCost must not be negative");
                    }

                    if (!await VariantExistsAsync(connection, transaction, variantId, ct))
                    {
                        return InventoryResult<ReceiptRecord>.Rejected($"no such variant: {variantId}");
                    }

                    checkedLines.Add(line);
                }

                if (idempotencyKey is { Length: > 200 })
                {
                    return InventoryResult<ReceiptRecord>.Rejected(
                        "an idempotency key may be at most 200 characters");
                }

                var idempotencyHash = idempotencyKey is null
                    ? null
                    : IdempotencyHashOf(branchId, checkedLines, CatalogRules.Trimmed(input.Note));

                await LockAsync(connection, transaction, branchId, checkedLines.Select(l => l.VariantId!.Value), ct);

                var receiptId = Guid.NewGuid();
                var inserted = false;
                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;

                    // The unique index on (tenant, key) is what settles a race between two
                    // retries: one insert wins and the other returns no row, in the same
                    // transaction, so the goods are posted once whatever the timing.
                    insert.CommandText = """
                        insert into receipts (tenant_id, id, branch_id, note, created_by, idempotency_key, idempotency_hash)
                        values (@tenantId, @id, @branchId, @note, @createdBy, @key, @hash)
                        on conflict (tenant_id, idempotency_key) where idempotency_key is not null do nothing
                        returning id
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", receiptId);
                    insert.Parameters.AddWithValue("@branchId", branchId);
                    insert.Parameters.AddWithValue("@note", (object?)CatalogRules.Trimmed(input.Note) ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@createdBy", actorUserId);
                    insert.Parameters.AddWithValue("@key", (object?)idempotencyKey ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@hash", (object?)idempotencyHash ?? DBNull.Value);
                    inserted = await insert.ExecuteScalarAsync(ct) is not null;
                }

                if (!inserted)
                {
                    // The key is already used. The same request is a retry, and the goods are
                    // already in: answer with the receipt that was created. A different request
                    // under the same key is refused, because answering with the first receipt
                    // would hide a second delivery.
                    await using var existing = connection.CreateCommand();
                    existing.Transaction = transaction;
                    existing.CommandText = """
                        select id, branch_id, note, created_at, idempotency_hash
                        from receipts
                        where tenant_id = @tenantId and idempotency_key = @key
                        """;
                    existing.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    existing.Parameters.AddWithValue("@key", idempotencyKey!);

                    Guid storedId;
                    Guid storedBranch;
                    string? storedNote;
                    DateTime storedAt;
                    string? storedHash;

                    await using (var reader = await existing.ExecuteReaderAsync(ct))
                    {
                        if (!await reader.ReadAsync(ct))
                        {
                            return InventoryResult<ReceiptRecord>.Conflict(
                                "that idempotency key is already used by another receipt; use a new one");
                        }

                        storedId = reader.GetGuid(0);
                        storedBranch = reader.GetGuid(1);
                        storedNote = reader.IsDBNull(2) ? null : reader.GetString(2);
                        storedAt = reader.GetDateTime(3);
                        storedHash = reader.IsDBNull(4) ? null : reader.GetString(4);
                    }

                    if (!string.Equals(storedHash, idempotencyHash, StringComparison.Ordinal))
                    {
                        return InventoryResult<ReceiptRecord>.Conflict(
                            "that idempotency key is already used by a different receipt; use a new one");
                    }

                    return InventoryResult<ReceiptRecord>.Ok(new ReceiptRecord(
                        storedId,
                        storedBranch,
                        storedNote,
                        checkedLines
                            .Select(l => new ReceiptLineRecord(l.VariantId!.Value, l.Quantity!.Value, l.UnitCost))
                            .ToList(),
                        storedAt,
                        Replayed: true));
                }

                foreach (var line in checkedLines)
                {
                    var variantId = line.VariantId!.Value;
                    var quantity = line.Quantity!.Value;

                    await using (var lineInsert = connection.CreateCommand())
                    {
                        lineInsert.Transaction = transaction;
                        lineInsert.CommandText = """
                            insert into receipt_lines (tenant_id, id, receipt_id, variant_id, quantity, unit_cost)
                            values (@tenantId, @id, @receiptId, @variantId, @quantity, @unitCost)
                            """;
                        lineInsert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                        lineInsert.Parameters.AddWithValue("@id", Guid.NewGuid());
                        lineInsert.Parameters.AddWithValue("@receiptId", receiptId);
                        lineInsert.Parameters.AddWithValue("@variantId", variantId);
                        lineInsert.Parameters.AddWithValue("@quantity", quantity);
                        lineInsert.Parameters.AddWithValue("@unitCost", (object?)line.UnitCost ?? DBNull.Value);
                        await lineInsert.ExecuteNonQueryAsync(ct);
                    }

                    await AddAsync(connection, transaction, branchId, variantId, quantity, ct);
                    await WriteMovementAsync(
                        connection, transaction, branchId, variantId, quantity, MovementKinds.Receive,
                        "receipt", receiptId, line.UnitCost, CatalogRules.Trimmed(input.Note), actorUserId, ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.StockReceived, AuditTargets.Branch,
                    branchId, new { receiptId, lines = checkedLines.Count }, ct);

                return InventoryResult<ReceiptRecord>.Ok(new ReceiptRecord(
                    receiptId,
                    branchId,
                    CatalogRules.Trimmed(input.Note),
                    checkedLines.Select(l => new ReceiptLineRecord(l.VariantId!.Value, l.Quantity!.Value, l.UnitCost)).ToList(),
                    DateTime.UtcNow));
            },
            cancellationToken);

    /// <summary>
    /// A hash of what the caller asked for. Canonical - the same fields in the same order
    /// whatever order the JSON arrived in - so a retried POST with the same key can be told
    /// apart from a different request that reuses the key.
    ///
    /// Every field the receipt response carries belongs in this hash. A replay answers with the
    /// lines from the request rather than the rows in the database, which is honest only because
    /// the hash covers every one of them: the next person who adds a field to the response and
    /// forgets this method gets a replay reporting something the stored receipt does not say,
    /// and it will be a money field.
    /// </summary>
    private static string IdempotencyHashOf(Guid branchId, IEnumerable<ReceiptLineInput> lines, string? note)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            branchId,
            note,
            lines = lines.Select(l => new
            {
                variantId = l.VariantId,
                quantity = l.Quantity,
                unitCost = l.UnitCost,
            }),
        });

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    // ---- writing stock off (or on) by hand ----

    public Task<InventoryResult<MovementRecord>> AdjustAsync(
        AdjustmentInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.BranchId is not { } branchId || input.VariantId is not { } variantId)
                {
                    return InventoryResult<MovementRecord>.Rejected("branchId and variantId are required");
                }

                if (input.Delta is not { } delta || delta == 0)
                {
                    return InventoryResult<MovementRecord>.Rejected("delta must be a non-zero number");
                }

                var note = CatalogRules.Trimmed(input.Note);
                if (note is null)
                {
                    // An adjustment is the one change with no document behind it, so it
                    // always says why.
                    return InventoryResult<MovementRecord>.Rejected("an adjustment needs a note saying why");
                }

                if (note.Length > InventoryRules.MaxNoteLength)
                {
                    return InventoryResult<MovementRecord>.Rejected("note is too long");
                }

                if (await LoadBranchAsync(connection, transaction, branchId, ct) is null)
                {
                    return InventoryResult<MovementRecord>.NotFound("no such branch");
                }

                if (!await VariantExistsAsync(connection, transaction, variantId, ct))
                {
                    return InventoryResult<MovementRecord>.Rejected($"no such variant: {variantId}");
                }

                await LockAsync(connection, transaction, branchId, [variantId], ct);

                if (delta < 0)
                {
                    if (await TakeAsync(connection, transaction, branchId, variantId, -delta, ct) is null)
                    {
                        return InventoryResult<MovementRecord>.Insufficient(
                            "there is not that much unreserved stock in this branch");
                    }
                }
                else
                {
                    await AddAsync(connection, transaction, branchId, variantId, delta, ct);
                }

                var movementId = await WriteMovementAsync(
                    connection, transaction, branchId, variantId, delta, MovementKinds.Adjust,
                    "adjustment", null, null, note, actorUserId, ct);

                await AuditAsync(connection, transaction, actorUserId, AuditActions.StockAdjusted, AuditTargets.Branch,
                    branchId, new { variantId, delta, note }, ct);

                return InventoryResult<MovementRecord>.Ok(new MovementRecord(
                    movementId, branchId, variantId, delta, MovementKinds.Adjust, "adjustment", null, null, note,
                    actorUserId, DateTime.UtcNow));
            },
            cancellationToken);

    // ---- reservations: the outbound path ----

    public Task<InventoryResult<ReservationRecord>> ReserveAsync(
        ReserveInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.BranchId is not { } branchId || input.VariantId is not { } variantId)
                {
                    return InventoryResult<ReservationRecord>.Rejected("branchId and variantId are required");
                }

                if (InventoryRules.CheckQuantity(input.Quantity) is { } problem)
                {
                    return InventoryResult<ReservationRecord>.Rejected(problem);
                }

                var quantity = input.Quantity!.Value;

                if (await LoadBranchAsync(connection, transaction, branchId, ct) is null)
                {
                    return InventoryResult<ReservationRecord>.NotFound("no such branch");
                }

                // Hold, but only if what is left is still enough: the same conditional
                // update the take uses, so reserved can never pass what was available.
                await using (var hold = connection.CreateCommand())
                {
                    hold.Transaction = transaction;
                    hold.CommandText = """
                        update stock
                        set reserved = reserved + @quantity, updated_at = now()
                        where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                          and on_hand - reserved >= @quantity
                        returning reserved
                        """;
                    hold.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    hold.Parameters.AddWithValue("@branchId", branchId);
                    hold.Parameters.AddWithValue("@variantId", variantId);
                    hold.Parameters.AddWithValue("@quantity", quantity);
                    if (await hold.ExecuteScalarAsync(ct) is null)
                    {
                        return InventoryResult<ReservationRecord>.Insufficient(
                            "there is not that much unreserved stock in this branch");
                    }
                }

                var id = Guid.NewGuid();
                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into reservations
                            (tenant_id, id, branch_id, variant_id, quantity, ref_type, ref_id, status, expires_at)
                        values (@tenantId, @id, @branchId, @variantId, @quantity, @refType, @refId, 'held', @expiresAt)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", id);
                    insert.Parameters.AddWithValue("@branchId", branchId);
                    insert.Parameters.AddWithValue("@variantId", variantId);
                    insert.Parameters.AddWithValue("@quantity", quantity);
                    insert.Parameters.AddWithValue("@refType", (object?)CatalogRules.Trimmed(input.RefType) ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@refId", (object?)input.RefId ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@expiresAt", (object?)input.ExpiresAt ?? DBNull.Value);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                return InventoryResult<ReservationRecord>.Ok(new ReservationRecord(
                    id, branchId, variantId, quantity, ReservationStatus.Held,
                    CatalogRules.Trimmed(input.RefType), input.RefId, input.ExpiresAt));
            },
            cancellationToken);

    /// <summary>
    /// Turns a hold into a sale: the stock leaves the shelf and the hold is gone, in one
    /// statement pair, so a consumed reservation can never be consumed twice.
    /// </summary>
    public Task<InventoryResult<ReservationRecord>> ConsumeReservationAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var reservation = await LoadReservationAsync(connection, transaction, id, ct);
                if (reservation is null)
                {
                    return InventoryResult<ReservationRecord>.NotFound("no such reservation");
                }

                if (reservation.Status != ReservationStatus.Held)
                {
                    return InventoryResult<ReservationRecord>.Conflict($"the reservation is already {reservation.Status}");
                }

                await LockAsync(connection, transaction, reservation.BranchId, [reservation.VariantId], ct);

                // The status moves first and only from held, so the second caller of this
                // endpoint finds nothing to consume.
                await using (var move = connection.CreateCommand())
                {
                    move.Transaction = transaction;
                    move.CommandText = """
                        update reservations set status = 'consumed'
                        where tenant_id = @tenantId and id = @id and status = 'held'
                        returning quantity
                        """;
                    move.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    move.Parameters.AddWithValue("@id", id);
                    if (await move.ExecuteScalarAsync(ct) is null)
                    {
                        return InventoryResult<ReservationRecord>.Conflict("the reservation is no longer held");
                    }
                }

                await using (var take = connection.CreateCommand())
                {
                    take.Transaction = transaction;
                    take.CommandText = """
                        update stock
                        set on_hand = on_hand - @quantity, reserved = reserved - @quantity, updated_at = now()
                        where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                          and reserved >= @quantity
                        """;
                    take.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    take.Parameters.AddWithValue("@branchId", reservation.BranchId);
                    take.Parameters.AddWithValue("@variantId", reservation.VariantId);
                    take.Parameters.AddWithValue("@quantity", reservation.Quantity);
                    await take.ExecuteNonQueryAsync(ct);
                }

                await WriteMovementAsync(
                    connection, transaction, reservation.BranchId, reservation.VariantId,
                    -reservation.Quantity, MovementKinds.Sale, "reservation", id, null, null, actorUserId, ct);

                return InventoryResult<ReservationRecord>.Ok(reservation with { Status = ReservationStatus.Consumed });
            },
            cancellationToken);

    public Task<InventoryResult<ReservationRecord>> ReleaseReservationAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var reservation = await LoadReservationAsync(connection, transaction, id, ct);
                if (reservation is null)
                {
                    return InventoryResult<ReservationRecord>.NotFound("no such reservation");
                }

                if (reservation.Status != ReservationStatus.Held)
                {
                    return InventoryResult<ReservationRecord>.Conflict($"the reservation is already {reservation.Status}");
                }

                await LockAsync(connection, transaction, reservation.BranchId, [reservation.VariantId], ct);

                await using (var move = connection.CreateCommand())
                {
                    move.Transaction = transaction;
                    move.CommandText = """
                        update reservations set status = 'released'
                        where tenant_id = @tenantId and id = @id and status = 'held'
                        """;
                    move.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    move.Parameters.AddWithValue("@id", id);
                    if (await move.ExecuteNonQueryAsync(ct) == 0)
                    {
                        return InventoryResult<ReservationRecord>.Conflict("the reservation is no longer held");
                    }
                }

                await using (var release = connection.CreateCommand())
                {
                    release.Transaction = transaction;
                    release.CommandText = """
                        update stock set reserved = reserved - @quantity, updated_at = now()
                        where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                          and reserved >= @quantity
                        """;
                    release.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    release.Parameters.AddWithValue("@branchId", reservation.BranchId);
                    release.Parameters.AddWithValue("@variantId", reservation.VariantId);
                    release.Parameters.AddWithValue("@quantity", reservation.Quantity);
                    await release.ExecuteNonQueryAsync(ct);
                }

                return InventoryResult<ReservationRecord>.Ok(reservation with { Status = ReservationStatus.Released });
            },
            cancellationToken);

    // ---- transfers ----

    public Task<InventoryResult<TransferRecord>> CreateTransferAsync(
        TransferInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.FromBranchId is not { } from || input.ToBranchId is not { } to)
                {
                    return InventoryResult<TransferRecord>.Rejected("fromBranchId and toBranchId are required");
                }

                if (from == to)
                {
                    return InventoryResult<TransferRecord>.Rejected("a transfer needs two different branches");
                }

                var lines = input.Lines ?? [];
                if (lines.Count == 0 || lines.Count > InventoryRules.MaxLinesPerDocument)
                {
                    return InventoryResult<TransferRecord>.Rejected(
                        $"a transfer needs between 1 and {InventoryRules.MaxLinesPerDocument} lines");
                }

                if (await LoadBranchAsync(connection, transaction, from, ct) is null
                    || await LoadBranchAsync(connection, transaction, to, ct) is null)
                {
                    return InventoryResult<TransferRecord>.NotFound("no such branch");
                }

                foreach (var line in lines)
                {
                    if (line.VariantId is not { } variantId)
                    {
                        return InventoryResult<TransferRecord>.Rejected("every line needs a variantId");
                    }

                    if (InventoryRules.CheckQuantity(line.Quantity) is { } problem)
                    {
                        return InventoryResult<TransferRecord>.Rejected(problem);
                    }

                    if (!await VariantExistsAsync(connection, transaction, variantId, ct))
                    {
                        return InventoryResult<TransferRecord>.Rejected($"no such variant: {variantId}");
                    }
                }

                var transferId = Guid.NewGuid();
                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into transfers (tenant_id, id, from_branch_id, to_branch_id, status, created_by)
                        values (@tenantId, @id, @from, @to, 'draft', @createdBy)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", transferId);
                    insert.Parameters.AddWithValue("@from", from);
                    insert.Parameters.AddWithValue("@to", to);
                    insert.Parameters.AddWithValue("@createdBy", actorUserId);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                foreach (var line in lines)
                {
                    await using var lineInsert = connection.CreateCommand();
                    lineInsert.Transaction = transaction;
                    lineInsert.CommandText = """
                        insert into transfer_lines (tenant_id, id, transfer_id, variant_id, quantity)
                        values (@tenantId, @id, @transferId, @variantId, @quantity)
                        """;
                    lineInsert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    lineInsert.Parameters.AddWithValue("@id", Guid.NewGuid());
                    lineInsert.Parameters.AddWithValue("@transferId", transferId);
                    lineInsert.Parameters.AddWithValue("@variantId", line.VariantId!.Value);
                    lineInsert.Parameters.AddWithValue("@quantity", line.Quantity!.Value);
                    await lineInsert.ExecuteNonQueryAsync(ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.TransferCreated,
                    AuditTargets.Branch, from, new { transferId, to, lines = lines.Count }, ct);

                return InventoryResult<TransferRecord>.Ok(
                    (await LoadTransferAsync(connection, transaction, transferId, ct))!);
            },
            cancellationToken);

    public Task<InventoryResult<TransferRecord>> SendTransferAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var transfer = await LoadTransferAsync(connection, transaction, id, ct);
                if (transfer is null)
                {
                    return InventoryResult<TransferRecord>.NotFound("no such transfer");
                }

                if (transfer.Status != TransferStatus.Draft)
                {
                    return InventoryResult<TransferRecord>.Conflict($"the transfer is already {transfer.Status}");
                }

                // The state moves first and only from draft: a second send finds nothing.
                if (!await MoveStatusAsync(connection, transaction, "transfers", id, TransferStatus.Draft,
                        TransferStatus.Sent, "sent_at", ct))
                {
                    return InventoryResult<TransferRecord>.Conflict("the transfer is no longer a draft");
                }

                await LockAsync(connection, transaction, transfer.FromBranchId,
                    transfer.Lines.Select(line => line.VariantId), ct);

                foreach (var line in transfer.Lines)
                {
                    if (await TakeAsync(connection, transaction, transfer.FromBranchId, line.VariantId, line.Quantity, ct) is null)
                    {
                        return InventoryResult<TransferRecord>.Insufficient(
                            $"branch has less than {line.Quantity} unreserved of one of the variants");
                    }

                    await WriteMovementAsync(
                        connection, transaction, transfer.FromBranchId, line.VariantId, -line.Quantity,
                        MovementKinds.TransferOut, "transfer", id, null, null, actorUserId, ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.TransferSent,
                    AuditTargets.Branch, transfer.FromBranchId, new { transferId = id }, ct);

                return InventoryResult<TransferRecord>.Ok(
                    (await LoadTransferAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    public Task<InventoryResult<TransferRecord>> ReceiveTransferAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var transfer = await LoadTransferAsync(connection, transaction, id, ct);
                if (transfer is null)
                {
                    return InventoryResult<TransferRecord>.NotFound("no such transfer");
                }

                if (transfer.Status != TransferStatus.Sent)
                {
                    return InventoryResult<TransferRecord>.Conflict($"the transfer is {transfer.Status}, not sent");
                }

                if (!await MoveStatusAsync(connection, transaction, "transfers", id, TransferStatus.Sent,
                        TransferStatus.Received, "received_at", ct))
                {
                    return InventoryResult<TransferRecord>.Conflict("the transfer is no longer sent");
                }

                await LockAsync(connection, transaction, transfer.ToBranchId,
                    transfer.Lines.Select(line => line.VariantId), ct);

                foreach (var line in transfer.Lines)
                {
                    await AddAsync(connection, transaction, transfer.ToBranchId, line.VariantId, line.Quantity, ct);
                    await WriteMovementAsync(
                        connection, transaction, transfer.ToBranchId, line.VariantId, line.Quantity,
                        MovementKinds.TransferIn, "transfer", id, null, null, actorUserId, ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.TransferReceived,
                    AuditTargets.Branch, transfer.ToBranchId, new { transferId = id }, ct);

                return InventoryResult<TransferRecord>.Ok(
                    (await LoadTransferAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    public Task<InventoryResult<TransferRecord>> CancelTransferAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var transfer = await LoadTransferAsync(connection, transaction, id, ct);
                if (transfer is null)
                {
                    return InventoryResult<TransferRecord>.NotFound("no such transfer");
                }

                // Only a draft can be cancelled: once it is sent the goods have physically
                // left, and a cancellation would be a lie about the shelf.
                if (!await MoveStatusAsync(connection, transaction, "transfers", id, TransferStatus.Draft,
                        TransferStatus.Cancelled, null, ct))
                {
                    return InventoryResult<TransferRecord>.Conflict("only a draft transfer can be cancelled");
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.TransferCancelled,
                    AuditTargets.Branch, transfer.FromBranchId, new { transferId = id }, ct);

                return InventoryResult<TransferRecord>.Ok(
                    (await LoadTransferAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    // ---- counts ----

    /// <summary>
    /// Locks one count row for the rest of the transaction. A scan and an apply on the same
    /// count serialize here, so neither can act on a picture of the lines that is already
    /// stale, and a scan that arrives after the apply is refused rather than lost.
    /// </summary>
    private async Task<bool> LockCountRowAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select 1 from stock_counts
            where tenant_id = @tenantId and id = @id
            for update
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", id);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    public Task<InventoryResult<CountRecord>> CreateCountAsync(
        CountInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (input.BranchId is not { } branchId)
                {
                    return InventoryResult<CountRecord>.Rejected("branchId is required");
                }

                if (await LoadBranchAsync(connection, transaction, branchId, ct) is null)
                {
                    return InventoryResult<CountRecord>.NotFound("no such branch");
                }

                var id = Guid.NewGuid();
                try
                {
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into stock_counts (tenant_id, id, branch_id, status, created_by)
                        values (@tenantId, @id, @branchId, 'open', @createdBy)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", id);
                    insert.Parameters.AddWithValue("@branchId", branchId);
                    insert.Parameters.AddWithValue("@createdBy", actorUserId);
                    await insert.ExecuteNonQueryAsync(ct);
                }
                catch (PostgresException exception)
                    when (exception.SqlState == PostgresErrorCodes.UniqueViolation
                          && exception.ConstraintName == "ux_stock_counts_one_open_per_branch")
                {
                    // One open count per branch: a second one would apply the same correction
                    // twice, so it is refused rather than recorded.
                    return InventoryResult<CountRecord>.Conflict("this branch already has an open count");
                }

                return InventoryResult<CountRecord>.Ok(
                    (await LoadCountAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    public Task<InventoryResult<CountRecord>> ScanCountAsync(
        Guid id,
        CountScanInput input,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                // The row is locked before it is read: a scan and an apply on one count take
                // turns, so whoever arrives second sees what the first one left behind.
                if (!await LockCountRowAsync(connection, transaction, id, ct))
                {
                    return InventoryResult<CountRecord>.NotFound("no such count");
                }

                var count = await LoadCountAsync(connection, transaction, id, ct);
                if (count is null)
                {
                    return InventoryResult<CountRecord>.NotFound("no such count");
                }

                if (count.Status != CountStatus.Open)
                {
                    return InventoryResult<CountRecord>.Conflict($"the count is already {count.Status}");
                }

                if (input.VariantId is not { } variantId)
                {
                    return InventoryResult<CountRecord>.Rejected("variantId is required");
                }

                if (input.Counted is not { } counted || counted < 0)
                {
                    return InventoryResult<CountRecord>.Rejected("counted must be zero or more");
                }

                if (!await VariantExistsAsync(connection, transaction, variantId, ct))
                {
                    return InventoryResult<CountRecord>.Rejected($"no such variant: {variantId}");
                }

                // What the system believed at the moment of the scan. The adjustment at
                // apply is the difference from this, not from whatever on_hand has become
                // by then, so a sale in between is not silently undone.
                var onHand = await OnHandAsync(connection, transaction, count.BranchId, variantId, ct);

                await using var upsert = connection.CreateCommand();
                upsert.Transaction = transaction;
                upsert.CommandText = """
                    insert into stock_count_lines
                        (tenant_id, id, count_id, variant_id, counted, on_hand_at_scan)
                    values (@tenantId, @id, @countId, @variantId, @counted, @onHandAtScan)
                    on conflict (tenant_id, count_id, variant_id)
                    do update set counted = excluded.counted, on_hand_at_scan = excluded.on_hand_at_scan
                    """;
                upsert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                upsert.Parameters.AddWithValue("@id", Guid.NewGuid());
                upsert.Parameters.AddWithValue("@countId", id);
                upsert.Parameters.AddWithValue("@variantId", variantId);
                upsert.Parameters.AddWithValue("@counted", counted);
                upsert.Parameters.AddWithValue("@onHandAtScan", onHand);
                await upsert.ExecuteNonQueryAsync(ct);

                return InventoryResult<CountRecord>.Ok(
                    (await LoadCountAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    public Task<InventoryResult<CountRecord>> ApplyCountAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                // The row is locked before it is read: a scan and an apply on one count take
                // turns, so whoever arrives second sees what the first one left behind.
                if (!await LockCountRowAsync(connection, transaction, id, ct))
                {
                    return InventoryResult<CountRecord>.NotFound("no such count");
                }

                var count = await LoadCountAsync(connection, transaction, id, ct);
                if (count is null)
                {
                    return InventoryResult<CountRecord>.NotFound("no such count");
                }

                if (count.Status != CountStatus.Open)
                {
                    return InventoryResult<CountRecord>.Conflict($"the count is already {count.Status}");
                }

                if (!await MoveStatusAsync(connection, transaction, "stock_counts", id, CountStatus.Open,
                        CountStatus.Applied, "applied_at", ct))
                {
                    return InventoryResult<CountRecord>.Conflict("the count is no longer open");
                }

                // The lines are read after the status moved and after the lock, so a scan that
                // committed before this point is included, and one that arrives later waits on
                // the lock and is then refused instead of being silently dropped.
                var lines = (await LoadCountAsync(connection, transaction, id, ct))!.Lines;

                await LockAsync(connection, transaction, count.BranchId,
                    lines.Select(line => line.VariantId), ct);

                foreach (var line in lines)
                {
                    var delta = line.Counted - line.OnHandAtScan;
                    if (delta == 0)
                    {
                        continue;
                    }

                    await AddSignedAsync(connection, transaction, count.BranchId, line.VariantId, delta, ct);
                    await WriteMovementAsync(
                        connection, transaction, count.BranchId, line.VariantId, delta, MovementKinds.Count,
                        "count", id, null, null, actorUserId, ct);
                }

                await AuditAsync(connection, transaction, actorUserId, AuditActions.CountApplied,
                    AuditTargets.Branch, count.BranchId, new { countId = id, lines = lines.Count }, ct);

                return InventoryResult<CountRecord>.Ok(
                    (await LoadCountAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    /// <summary>
    /// Holds several lines at once, for one document. All of them or none: the rows are
    /// locked in variant id order first, and a line that cannot be held aborts the whole
    /// call, which rolls back with the request's transaction.
    /// </summary>
    public Task<InventoryResult<List<Guid>>> ReserveManyAsync(
        Guid branchId,
        IReadOnlyList<(Guid VariantId, int Quantity)> lines,
        string refType,
        Guid refId,
        CancellationToken cancellationToken,
        bool respectSafetyReserve = false) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (lines.Count == 0)
                {
                    return InventoryResult<List<Guid>>.Rejected("there is nothing to hold");
                }

                if (await LoadBranchAsync(connection, transaction, branchId, ct) is null)
                {
                    return InventoryResult<List<Guid>>.NotFound("no such branch");
                }

                await LockAsync(connection, transaction, branchId, lines.Select(line => line.VariantId), ct);

                var ids = new List<Guid>();
                foreach (var line in lines)
                {
                    await using var hold = connection.CreateCommand();
                    hold.Transaction = transaction;
                    hold.CommandText = """
                        update stock s
                        set reserved = s.reserved + @quantity, updated_at = now()
                        from branches b
                        where s.tenant_id = @tenantId and s.branch_id = @branchId and s.variant_id = @variantId
                          and b.tenant_id = s.tenant_id and b.id = s.branch_id
                          and s.on_hand - s.reserved
                              - (case when @respectSafetyReserve then b.safety_reserve else 0 end) >= @quantity
                        returning s.reserved
                        """;
                    hold.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    hold.Parameters.AddWithValue("@branchId", branchId);
                    hold.Parameters.AddWithValue("@variantId", line.VariantId);
                    hold.Parameters.AddWithValue("@quantity", line.Quantity);
                    hold.Parameters.AddWithValue("@respectSafetyReserve", respectSafetyReserve);
                    if (await hold.ExecuteScalarAsync(ct) is null)
                    {
                        return InventoryResult<List<Guid>>.Insufficient(
                            "there is not enough unreserved stock for one of the lines");
                    }

                    var id = Guid.NewGuid();
                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into reservations
                            (tenant_id, id, branch_id, variant_id, quantity, ref_type, ref_id, status)
                        values (@tenantId, @id, @branchId, @variantId, @quantity, @refType, @refId, 'held')
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", id);
                    insert.Parameters.AddWithValue("@branchId", branchId);
                    insert.Parameters.AddWithValue("@variantId", line.VariantId);
                    insert.Parameters.AddWithValue("@quantity", line.Quantity);
                    insert.Parameters.AddWithValue("@refType", refType);
                    insert.Parameters.AddWithValue("@refId", refId);
                    await insert.ExecuteNonQueryAsync(ct);
                    ids.Add(id);
                }

                return InventoryResult<List<Guid>>.Ok(ids);
            },
            cancellationToken);

    /// <summary>Turns every hold of one document into a sale. Each hold moves once.</summary>
    public Task<InventoryResult<int>> ConsumeHoldsAsync(
        string refType,
        Guid refId,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var holds = await LoadHoldsAsync(connection, transaction, refType, refId, ct);
                var consumed = 0;
                foreach (var hold in holds)
                {
                    await LockAsync(connection, transaction, hold.BranchId, [hold.VariantId], ct);

                    await using (var move = connection.CreateCommand())
                    {
                        move.Transaction = transaction;
                        move.CommandText = """
                            update reservations set status = 'consumed'
                            where tenant_id = @tenantId and id = @id and status = 'held'
                            """;
                        move.Parameters.AddWithValue("@tenantId", _session.TenantId);
                        move.Parameters.AddWithValue("@id", hold.Id);
                        if (await move.ExecuteNonQueryAsync(ct) == 0)
                        {
                            continue;
                        }
                    }

                    await using (var take = connection.CreateCommand())
                    {
                        take.Transaction = transaction;
                        take.CommandText = """
                            update stock
                            set on_hand = on_hand - @quantity, reserved = reserved - @quantity, updated_at = now()
                            where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                              and reserved >= @quantity
                            """;
                        take.Parameters.AddWithValue("@tenantId", _session.TenantId);
                        take.Parameters.AddWithValue("@branchId", hold.BranchId);
                        take.Parameters.AddWithValue("@variantId", hold.VariantId);
                        take.Parameters.AddWithValue("@quantity", hold.Quantity);
                        await take.ExecuteNonQueryAsync(ct);
                    }

                    await WriteMovementAsync(
                        connection, transaction, hold.BranchId, hold.VariantId, -hold.Quantity,
                        MovementKinds.Sale, refType, refId, null, null, actorUserId, ct);
                    consumed++;
                }

                return InventoryResult<int>.Ok(consumed);
            },
            cancellationToken);

    /// <summary>Gives every hold of one document back. Each hold releases once.</summary>
    public Task<InventoryResult<int>> ReleaseHoldsAsync(
        string refType,
        Guid refId,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) => InventoryResult<int>.Ok(
                await ReleaseHoldsCoreAsync(connection, transaction, _session.TenantId, refType, refId, ct)),
            cancellationToken);

    /// <summary>
    /// Gives every hold of one document back, on whatever connection the caller holds. The
    /// request path reaches it through the tenant session; the expiry job reaches it with the
    /// owner connection and the tenant it is working on. One implementation, so a hold is
    /// released the same way wherever the call comes from.
    /// </summary>
    internal static async Task<int> ReleaseHoldsCoreAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string refType,
        Guid refId,
        CancellationToken cancellationToken)
    {
        var holds = new List<(Guid Id, Guid BranchId, Guid VariantId, int Quantity)>();
        await using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = """
                select id, branch_id, variant_id, quantity from reservations
                where tenant_id = @tenantId and ref_type = @refType and ref_id = @refId and status = 'held'
                order by variant_id
                for update
                """;
            select.Parameters.AddWithValue("@tenantId", tenantId);
            select.Parameters.AddWithValue("@refType", refType);
            select.Parameters.AddWithValue("@refId", refId);

            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                holds.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt32(3)));
            }
        }

        var released = 0;
        foreach (var hold in holds)
        {
            await using (var move = connection.CreateCommand())
            {
                move.Transaction = transaction;
                move.CommandText = """
                    update reservations set status = 'released'
                    where tenant_id = @tenantId and id = @id and status = 'held'
                    """;
                move.Parameters.AddWithValue("@tenantId", tenantId);
                move.Parameters.AddWithValue("@id", hold.Id);
                if (await move.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    continue;
                }
            }

            await using (var give = connection.CreateCommand())
            {
                give.Transaction = transaction;
                give.CommandText = """
                    update stock set reserved = reserved - @quantity, updated_at = now()
                    where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId
                      and reserved >= @quantity
                    """;
                give.Parameters.AddWithValue("@tenantId", tenantId);
                give.Parameters.AddWithValue("@branchId", hold.BranchId);
                give.Parameters.AddWithValue("@variantId", hold.VariantId);
                give.Parameters.AddWithValue("@quantity", hold.Quantity);
                await give.ExecuteNonQueryAsync(cancellationToken);
            }

            released++;
        }

        return released;
    }

    /// <summary>Adds stock back for a return that came back sellable.</summary>
    public Task<InventoryResult<int>> ReturnStockAsync(
        Guid branchId,
        Guid variantId,
        int quantity,
        string refType,
        Guid refId,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (quantity <= 0)
                {
                    return InventoryResult<int>.Rejected("quantity must be positive");
                }

                await LockAsync(connection, transaction, branchId, [variantId], ct);
                await AddAsync(connection, transaction, branchId, variantId, quantity, ct);
                await WriteMovementAsync(
                    connection, transaction, branchId, variantId, quantity, MovementKinds.Return,
                    refType, refId, null, null, actorUserId, ct);
                return InventoryResult<int>.Ok(quantity);
            },
            cancellationToken);

    private async Task<List<ReservationRecord>> LoadHoldsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string refType,
        Guid refId,
        CancellationToken cancellationToken)
    {
        var holds = new List<ReservationRecord>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, branch_id, variant_id, quantity, status, ref_type, ref_id, expires_at
            from reservations
            where tenant_id = @tenantId and ref_type = @refType and ref_id = @refId and status = 'held'
            order by variant_id
            for update
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@refType", refType);
        command.Parameters.AddWithValue("@refId", refId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            holds.Add(new ReservationRecord(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt32(3), reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetGuid(6),
                reader.IsDBNull(7) ? null : reader.GetDateTime(7)));
        }

        return holds;
    }

    // ---- reads ----

    public Task<List<BranchRecord>> ListBranchesAsync(CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var branches = new List<BranchRecord>();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, name, is_active, is_online, safety_reserve
                    from branches
                    where tenant_id = @tenantId
                    order by is_online desc, name
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    branches.Add(new BranchRecord(
                        reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2),
                        reader.GetBoolean(3), reader.GetInt32(4)));
                }

                return branches;
            },
            cancellationToken);

    public Task<StockPage> ListStockAsync(
        Guid? branchId,
        Guid? variantId,
        string? search,
        string? cursor,
        int limit,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var (cursorBranch, cursorVariant) = DecodeStockCursor(cursor);
                var take = Math.Clamp(limit, 1, InventoryRules.MaxPageSize);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select s.branch_id, s.variant_id, v.sku, s.on_hand, s.reserved, s.updated_at,
                           b.safety_reserve
                    from stock s
                    join branches b on b.tenant_id = s.tenant_id and b.id = s.branch_id
                    join variants v on v.tenant_id = s.tenant_id and v.id = s.variant_id
                    where s.tenant_id = @tenantId
                      and (@branchId::uuid is null or s.branch_id = @branchId::uuid)
                      and (@variantId::uuid is null or s.variant_id = @variantId::uuid)
                      and (@search::text is null or v.sku ilike @search::text)
                      and (@cursorBranch::uuid is null
                           or (s.branch_id, s.variant_id) > (@cursorBranch::uuid, @cursorVariant::uuid))
                    order by s.branch_id, s.variant_id
                    limit @take
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
                command.Parameters.AddWithValue("@variantId", (object?)variantId ?? DBNull.Value);
                command.Parameters.AddWithValue("@search",
                    (object?)(string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%") ?? DBNull.Value);
                command.Parameters.AddWithValue("@cursorBranch", (object?)cursorBranch ?? DBNull.Value);
                command.Parameters.AddWithValue("@cursorVariant", (object?)cursorVariant ?? DBNull.Value);
                command.Parameters.AddWithValue("@take", take + 1);

                var items = new List<StockRow>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var onHand = reader.GetInt32(3);
                    var reserved = reader.GetInt32(4);
                    items.Add(new StockRow(
                        reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2),
                        onHand, reserved,
                        InventoryRules.Available(onHand, reserved, reader.GetInt32(6)),
                        reader.GetDateTime(5)));
                }

                string? next = null;
                if (items.Count > take)
                {
                    items.RemoveAt(items.Count - 1);
                    var last = items[^1];
                    next = EncodeCursor(last.BranchId.ToString(), last.VariantId.ToString());
                }

                return new StockPage(items, next);
            },
            cancellationToken);

    public Task<MovementPage> ListMovementsAsync(
        Guid? branchId,
        Guid? variantId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var (cursorAt, cursorId) = DecodeMovementCursor(cursor);
                var take = Math.Clamp(limit, 1, InventoryRules.MaxPageSize);

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select id, branch_id, variant_id, delta, kind, ref_type, ref_id, unit_cost, note,
                           actor_user_id, created_at
                    from stock_movements
                    where tenant_id = @tenantId
                      and (@branchId::uuid is null or branch_id = @branchId::uuid)
                      and (@variantId::uuid is null or variant_id = @variantId::uuid)
                      and (@cursorAt::timestamptz is null
                           or (created_at, id) < (@cursorAt::timestamptz, @cursorId::bigint))
                    order by created_at desc, id desc
                    limit @take
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@branchId", (object?)branchId ?? DBNull.Value);
                command.Parameters.AddWithValue("@variantId", (object?)variantId ?? DBNull.Value);
                command.Parameters.AddWithValue("@cursorAt", (object?)cursorAt ?? DBNull.Value);
                command.Parameters.AddWithValue("@cursorId", (object?)cursorId ?? DBNull.Value);
                command.Parameters.AddWithValue("@take", take + 1);

                var items = new List<MovementRecord>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    items.Add(new MovementRecord(
                        reader.GetInt64(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt32(3),
                        reader.GetString(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5),
                        reader.IsDBNull(6) ? null : reader.GetGuid(6),
                        reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                        reader.IsDBNull(8) ? null : reader.GetString(8),
                        reader.IsDBNull(9) ? null : reader.GetGuid(9),
                        reader.GetDateTime(10)));
                }

                string? next = null;
                if (items.Count > take)
                {
                    items.RemoveAt(items.Count - 1);
                    var last = items[^1];
                    next = EncodeCursor(
                        last.CreatedAt.ToUniversalTime().ToString("O"),
                        last.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                return new MovementPage(items, next);
            },
            cancellationToken);

    public Task<InventoryResult<TransferRecord>> GetTransferAsync(Guid id, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var transfer = await LoadTransferAsync(connection, transaction, id, ct);
                return transfer is null
                    ? InventoryResult<TransferRecord>.NotFound("no such transfer")
                    : InventoryResult<TransferRecord>.Ok(transfer);
            },
            cancellationToken);

    public Task<InventoryResult<CountRecord>> GetCountAsync(Guid id, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var count = await LoadCountAsync(connection, transaction, id, ct);
                return count is null
                    ? InventoryResult<CountRecord>.NotFound("no such count")
                    : InventoryResult<CountRecord>.Ok(count);
            },
            cancellationToken);

    // ---- helpers ----

    /// <summary>Moves a document's state, and only from the state the caller expects.</summary>
    private async Task<bool> MoveStatusAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string table,
        Guid id,
        string from,
        string to,
        string? timestampColumn,
        CancellationToken cancellationToken)
    {
        var stamp = timestampColumn is null ? string.Empty : $", {timestampColumn} = now()";
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            update {table} set status = @to{stamp}
            where tenant_id = @tenantId and id = @id and status = @from
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", to);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    /// <summary>Adds a signed delta without a guard, for a count: the shelf may go negative.</summary>
    private async Task AddSignedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid branchId,
        Guid variantId,
        int delta,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into stock (tenant_id, branch_id, variant_id, on_hand, reserved)
            values (@tenantId, @branchId, @variantId, @delta, 0)
            on conflict (tenant_id, branch_id, variant_id)
            do update set on_hand = stock.on_hand + @delta, updated_at = now()
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@branchId", branchId);
        command.Parameters.AddWithValue("@variantId", variantId);
        command.Parameters.AddWithValue("@delta", delta);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<BranchRecord?> LoadBranchAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, name, is_active, is_online, safety_reserve
            from branches where tenant_id = @tenantId and id = @id
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new BranchRecord(
            reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetInt32(4));
    }

    private async Task<ReservationRecord?> LoadReservationAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select id, branch_id, variant_id, quantity, status, ref_type, ref_id, expires_at
            from reservations where tenant_id = @tenantId and id = @id
            for update
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new ReservationRecord(
            reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt32(3), reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6),
            reader.IsDBNull(7) ? null : reader.GetDateTime(7));
    }

    private async Task<TransferRecord?> LoadTransferAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        Guid from, to;
        string status;
        DateTime createdAt;
        DateTime? sentAt, receivedAt;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                select from_branch_id, to_branch_id, status, created_at, sent_at, received_at
                from transfers where tenant_id = @tenantId and id = @id
                """;
            command.Parameters.AddWithValue("@tenantId", _session.TenantId);
            command.Parameters.AddWithValue("@id", id);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            from = reader.GetGuid(0);
            to = reader.GetGuid(1);
            status = reader.GetString(2);
            createdAt = reader.GetDateTime(3);
            sentAt = reader.IsDBNull(4) ? null : reader.GetDateTime(4);
            receivedAt = reader.IsDBNull(5) ? null : reader.GetDateTime(5);
        }

        var lines = new List<TransferLineRecord>();
        await using (var lineCommand = connection.CreateCommand())
        {
            lineCommand.Transaction = transaction;
            lineCommand.CommandText = """
                select variant_id, quantity from transfer_lines
                where tenant_id = @tenantId and transfer_id = @id
                order by variant_id
                """;
            lineCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            lineCommand.Parameters.AddWithValue("@id", id);

            await using var reader = await lineCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                lines.Add(new TransferLineRecord(reader.GetGuid(0), reader.GetInt32(1)));
            }
        }

        return new TransferRecord(id, from, to, status, lines, createdAt, sentAt, receivedAt);
    }

    private async Task<CountRecord?> LoadCountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        Guid branchId;
        string status;
        DateTime createdAt;
        DateTime? appliedAt;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                select branch_id, status, created_at, applied_at
                from stock_counts where tenant_id = @tenantId and id = @id
                """;
            command.Parameters.AddWithValue("@tenantId", _session.TenantId);
            command.Parameters.AddWithValue("@id", id);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            branchId = reader.GetGuid(0);
            status = reader.GetString(1);
            createdAt = reader.GetDateTime(2);
            appliedAt = reader.IsDBNull(3) ? null : reader.GetDateTime(3);
        }

        var lines = new List<CountLineRecord>();
        await using (var lineCommand = connection.CreateCommand())
        {
            lineCommand.Transaction = transaction;
            lineCommand.CommandText = """
                select variant_id, counted, on_hand_at_scan from stock_count_lines
                where tenant_id = @tenantId and count_id = @id
                order by variant_id
                """;
            lineCommand.Parameters.AddWithValue("@tenantId", _session.TenantId);
            lineCommand.Parameters.AddWithValue("@id", id);

            await using var reader = await lineCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var counted = reader.GetInt32(1);
                var atScan = reader.GetInt32(2);
                lines.Add(new CountLineRecord(reader.GetGuid(0), counted, atScan, counted - atScan));
            }
        }

        return new CountRecord(id, branchId, status, lines, createdAt, appliedAt);
    }

    private async Task<bool> VariantExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid variantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select exists (select 1 from variants where tenant_id = @tenantId and id = @id)";
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", variantId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task<int> OnHandAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid branchId,
        Guid variantId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select coalesce((select on_hand from stock
                              where tenant_id = @tenantId and branch_id = @branchId and variant_id = @variantId), 0)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@branchId", branchId);
        command.Parameters.AddWithValue("@variantId", variantId);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task<bool> NameTakenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string name,
        Guid? exceptId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select exists (
                select 1 from branches
                where tenant_id = @tenantId and lower(name) = lower(@name)
                  and (@exceptId::uuid is null or id <> @exceptId::uuid))
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@name", name);
        command.Parameters.AddWithValue("@exceptId", (object?)exceptId ?? DBNull.Value);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Makes one branch the online one: the previous one steps down in the same transaction,
    /// so the partial unique index can never be violated by a request that is half applied.
    /// </summary>
    private async Task ClearOnlineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid exceptId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            update branches set is_online = false
            where tenant_id = @tenantId and is_online and id <> @exceptId
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@exceptId", exceptId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid actorUserId,
        string action,
        string targetType,
        Guid targetId,
        object details,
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
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@targetType", targetType);
        command.Parameters.AddWithValue("@targetId", targetId);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string EncodeCursor(string first, string second) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{first}:{second}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string[] DecodeCursorParts(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return [];
        }

        try
        {
            var padded = cursor.Replace('-', '+').Replace('_', '/');
            padded += new string('=', (4 - (padded.Length % 4)) % 4);
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded)).Split(':');
        }
        catch (FormatException)
        {
            return [];
        }
    }

    private static (Guid? Branch, Guid? Variant) DecodeStockCursor(string? cursor)
    {
        var parts = DecodeCursorParts(cursor);
        return parts.Length == 2 && Guid.TryParse(parts[0], out var branch) && Guid.TryParse(parts[1], out var variant)
            ? (branch, variant)
            : (null, null);
    }

    private static (DateTime? At, long? Id) DecodeMovementCursor(string? cursor)
    {
        var parts = DecodeCursorParts(cursor);
        return parts.Length == 2
               && DateTime.TryParse(parts[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
               && long.TryParse(parts[1], out var id)
            ? (at, id)
            : (null, null);
    }
}

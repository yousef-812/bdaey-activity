using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bdaey.Api.Catalog;
using Bdaey.Api.Identity;
using Bdaey.Api.Inventory;
using Bdaey.Api.Tenancy;
using Npgsql;

namespace Bdaey.Api.Storefront;

/// <summary>
/// Orders: what a guest places and what the shop does with it.
///
/// The server owns every number. A guest sends variant ids and quantities; the price, the
/// shipping fee and the total are read from the catalog and the zones at the moment of the
/// order, and the item rows keep the name and price they were sold at. A tampered client
/// price is not rejected, it is simply not read.
///
/// Stock is held through <see cref="InventoryService"/>, which is the only writer of stock:
/// placing an order holds the lines, shipping it consumes the hold, cancelling or expiring it
/// gives the hold back. Every transition is a conditional update on the current status, so a
/// transition applies once even if two people press it.
/// </summary>
public sealed class OrderService
{
    private readonly TenantSession _session;
    private readonly TenantDb _db;
    private readonly InventoryService _inventory;
    private readonly StorefrontService _storefront;

    public OrderService(
        TenantSession session,
        TenantDb db,
        InventoryService inventory,
        StorefrontService storefront)
    {
        _session = session;
        _db = db;
        _inventory = inventory;
        _storefront = storefront;
    }

    /// <summary>What the order would cost, priced by the server, before anyone commits to it.</summary>
    public Task<StoreResult<CartQuoteView>> QuoteAsync(
        StoreOrderInput input,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var priced = await PriceAsync(connection, transaction, input.Items, ct);
                if (priced.Error is not null)
                {
                    return StoreResult<CartQuoteView>.Rejected(priced.Error);
                }

                var fulfilment = CatalogRules.Trimmed(input.Fulfilment) ?? Fulfilments.Delivery;
                var shipping = await ShippingAsync(connection, transaction, fulfilment, input.Governorate, ct);
                if (shipping.Error is not null)
                {
                    return StoreResult<CartQuoteView>.Rejected(shipping.Error);
                }

                var available = priced.Lines.All(line => line.Available);
                return StoreResult<CartQuoteView>.Ok(new CartQuoteView(
                    priced.Lines,
                    priced.Subtotal,
                    shipping.Fee,
                    0m,
                    priced.Subtotal + shipping.Fee,
                    available));
            },
            cancellationToken);

    public Task<StoreResult<StoreOrderView>> CreateAsync(
        StoreOrderInput input,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var phone = StorefrontRules.NormalizePhone(input.Phone);
                if (!StorefrontRules.IsValidPhone(phone))
                {
                    return StoreResult<StoreOrderView>.Rejected("phone must be an Egyptian mobile number");
                }

                var paymentMethod = CatalogRules.Trimmed(input.PaymentMethod) ?? PaymentMethods.CashOnDelivery;
                if (!PaymentMethods.IsValid(paymentMethod))
                {
                    return StoreResult<StoreOrderView>.Rejected("paymentMethod must be cod or transfer");
                }

                var fulfilment = CatalogRules.Trimmed(input.Fulfilment) ?? Fulfilments.Delivery;
                if (fulfilment is not (Fulfilments.Delivery or Fulfilments.Pickup))
                {
                    return StoreResult<StoreOrderView>.Rejected("fulfilment must be delivery or pickup");
                }

                var idempotencyKey = CatalogRules.Trimmed(input.IdempotencyKey);
                if (idempotencyKey is { Length: > 100 })
                {
                    return StoreResult<StoreOrderView>.Rejected("idempotencyKey is too long");
                }

                // A guest has no account to hold responsible for what they send, so what they
                // send is capped here: a name, an address and a note are short things, and an
                // order that stores a megabyte of them is one the shop has to render forever.
                var name = CatalogRules.Trimmed(input.Name);
                if (name is { Length: > StorefrontRules.MaxNameLength })
                {
                    return StoreResult<StoreOrderView>.Rejected(
                        $"a name is at most {StorefrontRules.MaxNameLength} characters");
                }

                var note = CatalogRules.Trimmed(input.Note);
                if (note is { Length: > StorefrontRules.MaxNoteLength })
                {
                    return StoreResult<StoreOrderView>.Rejected(
                        $"a note is at most {StorefrontRules.MaxNoteLength} characters");
                }

                if (input.Address is { } address
                    && address.GetRawText().Length > StorefrontRules.MaxAddressLength)
                {
                    return StoreResult<StoreOrderView>.Rejected(
                        $"an address is at most {StorefrontRules.MaxAddressLength} characters");
                }

                // One phone at a time: the limit and the blocklist are both read here, so two
                // parallel requests from one phone cannot both pass the check.
                await LockPhoneAsync(connection, transaction, phone, ct);

                await using (var blocked = connection.CreateCommand())
                {
                    blocked.Transaction = transaction;
                    blocked.CommandText = "select exists (select 1 from blocked_phones where tenant_id = @tenantId and phone = @phone)";
                    blocked.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    blocked.Parameters.AddWithValue("@phone", phone);
                    if ((bool)(await blocked.ExecuteScalarAsync(ct))!)
                    {
                        return StoreResult<StoreOrderView>.Unavailable("this phone cannot place orders at this shop");
                    }
                }

                if (idempotencyKey is not null)
                {
                    var existing = await ExistingOrderAsync(connection, transaction, idempotencyKey, ct);
                    if (existing is not null)
                    {
                        // The same request twice is one order. The token is not returned again:
                        // it was shown once, and a hash is all the shop keeps.
                        return StoreResult<StoreOrderView>.Ok(existing with { TrackingToken = null });
                    }
                }

                await using (var open = connection.CreateCommand())
                {
                    open.Transaction = transaction;
                    open.CommandText = """
                        select count(*)
                        from orders o
                        join customers c on c.tenant_id = o.tenant_id and c.id = o.customer_id
                        where o.tenant_id = @tenantId and c.phone = @phone
                          and o.status in ('pending', 'confirmed')
                        """;
                    open.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    open.Parameters.AddWithValue("@phone", phone);
                    if ((long)(await open.ExecuteScalarAsync(ct))! >= StorefrontRules.MaxOpenOrdersPerPhone)
                    {
                        return StoreResult<StoreOrderView>.Unavailable(
                            $"a phone can have at most {StorefrontRules.MaxOpenOrdersPerPhone} open orders");
                    }
                }

                var priced = await PriceAsync(connection, transaction, input.Items, ct);
                if (priced.Error is not null)
                {
                    return StoreResult<StoreOrderView>.Rejected(priced.Error);
                }

                var shipping = await ShippingAsync(connection, transaction, fulfilment, input.Governorate, ct);
                if (shipping.Error is not null)
                {
                    return StoreResult<StoreOrderView>.Rejected(shipping.Error);
                }

                if (fulfilment == Fulfilments.Delivery && input.Address is not { ValueKind: JsonValueKind.Object })
                {
                    return StoreResult<StoreOrderView>.Rejected("a delivery order needs an address");
                }

                var branchId = await OnlineBranchAsync(connection, transaction, ct);
                if (branchId is null)
                {
                    return StoreResult<StoreOrderView>.Unavailable("the shop is not taking orders right now");
                }

                var customerId = await UpsertCustomerAsync(connection, transaction, phone, name, ct);

                var orderId = Guid.NewGuid();
                var number = await NextNumberAsync(connection, transaction, ct);
                var token = NewToken();
                var total = priced.Subtotal + shipping.Fee;

                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        insert into orders (tenant_id, id, number, customer_id, status, fulfilment, address,
                                            subtotal, shipping_fee, discount, total, payment_method, payment_status,
                                            tracking_hash, idempotency_key, expires_at)
                        values (@tenantId, @id, @number, @customerId, 'pending', @fulfilment, @address::jsonb,
                                @subtotal, @shippingFee, 0, @total, @paymentMethod, 'unpaid',
                                @trackingHash, @idempotencyKey,
                                case when @paymentMethod = 'transfer' then now() + interval '24 hours' else null end)
                        """;
                    insert.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    insert.Parameters.AddWithValue("@id", orderId);
                    insert.Parameters.AddWithValue("@number", number);
                    insert.Parameters.AddWithValue("@customerId", customerId);
                    insert.Parameters.AddWithValue("@fulfilment", fulfilment);
                    insert.Parameters.AddWithValue("@address",
                        (object?)(fulfilment == Fulfilments.Delivery ? input.Address!.Value.GetRawText() : null) ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@subtotal", priced.Subtotal);
                    insert.Parameters.AddWithValue("@shippingFee", shipping.Fee);
                    insert.Parameters.AddWithValue("@total", total);
                    insert.Parameters.AddWithValue("@paymentMethod", paymentMethod);
                    insert.Parameters.AddWithValue("@trackingHash", Hash(token));
                    insert.Parameters.AddWithValue("@idempotencyKey", (object?)idempotencyKey ?? DBNull.Value);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                foreach (var line in priced.Lines)
                {
                    await using var item = connection.CreateCommand();
                    item.Transaction = transaction;
                    item.CommandText = """
                        insert into order_items (tenant_id, id, order_id, variant_id, name_snapshot, unit_price, quantity)
                        values (@tenantId, @id, @orderId, @variantId, @name, @unitPrice, @quantity)
                        """;
                    item.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    item.Parameters.AddWithValue("@id", Guid.NewGuid());
                    item.Parameters.AddWithValue("@orderId", orderId);
                    item.Parameters.AddWithValue("@variantId", line.VariantId);
                    item.Parameters.AddWithValue("@name", line.Name);
                    item.Parameters.AddWithValue("@unitPrice", line.UnitPrice);
                    item.Parameters.AddWithValue("@quantity", line.Quantity);
                    await item.ExecuteNonQueryAsync(ct);
                }

                // The hold goes on after the order exists, in the same transaction: if the
                // shelf cannot cover it, nothing of this order survives the rollback. The
                // shop's safety reserve is part of what is not for sale, exactly as the quote
                // told the guest, so the hold leaves it alone.
                var hold = await _inventory.ReserveManyAsync(
                    branchId.Value,
                    priced.Lines.Select(line => (line.VariantId, line.Quantity)).ToList(),
                    "order",
                    orderId,
                    ct,
                    respectSafetyReserve: true);

                if (hold.Outcome != InventoryOutcome.Ok)
                {
                    return StoreResult<StoreOrderView>.Unavailable(
                        hold.Message ?? "there is not enough stock for this order");
                }

                await EventAsync(connection, transaction, orderId, "placed", note, null, ct);
                await AuditAsync(connection, transaction, null, AuditActions.OrderPlaced, orderId,
                    new { number, total, items = priced.Lines.Count }, ct);

                return StoreResult<StoreOrderView>.Ok(new StoreOrderView(
                    number, OrderStatus.Pending, priced.Subtotal, shipping.Fee, 0m, total,
                    paymentMethod, PaymentStatuses.Unpaid, fulfilment, token,
                    paymentMethod == PaymentMethods.Transfer ? DateTime.UtcNow.Add(StorefrontRules.TransferHold) : null));
            },
            cancellationToken);

    // ---- tracking and staff reads ----

    public Task<StoreResult<TrackedOrderView>> TrackAsync(
        OrderTrackInput input,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var number = CatalogRules.Trimmed(input.Number);
                var token = CatalogRules.Trimmed(input.Token);
                if (number is null || token is null)
                {
                    return StoreResult<TrackedOrderView>.Rejected("number and token are required");
                }

                Guid orderId;
                string status, paymentStatus, fulfilment;
                decimal total;
                DateTime createdAt;

                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        select id, status, payment_status, fulfilment, total, created_at
                        from orders
                        where tenant_id = @tenantId and number = @number and tracking_hash = @hash
                        """;
                    command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    command.Parameters.AddWithValue("@number", number);
                    command.Parameters.AddWithValue("@hash", Hash(token));

                    await using var reader = await command.ExecuteReaderAsync(ct);
                    if (!await reader.ReadAsync(ct))
                    {
                        // The number alone is not enough, and the answer says nothing about
                        // whether the number exists.
                        return StoreResult<TrackedOrderView>.NotFound("no order matches that number and token");
                    }

                    orderId = reader.GetGuid(0);
                    status = reader.GetString(1);
                    paymentStatus = reader.GetString(2);
                    fulfilment = reader.GetString(3);
                    total = reader.GetDecimal(4);
                    createdAt = reader.GetDateTime(5);
                }

                var items = new List<TrackedOrderLine>();
                await using (var item = connection.CreateCommand())
                {
                    item.Transaction = transaction;
                    item.CommandText = """
                        select name_snapshot, quantity, unit_price from order_items
                        where tenant_id = @tenantId and order_id = @orderId
                        order by name_snapshot
                        """;
                    item.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    item.Parameters.AddWithValue("@orderId", orderId);

                    await using var reader = await item.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        items.Add(new TrackedOrderLine(reader.GetString(0), reader.GetInt32(1), reader.GetDecimal(2)));
                    }
                }

                return StoreResult<TrackedOrderView>.Ok(new TrackedOrderView(
                    number, status, paymentStatus, fulfilment, items, total, createdAt));
            },
            cancellationToken);

    public Task<OrderPage> ListAsync(
        string? status,
        string? cursor,
        int limit,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var take = Math.Clamp(limit, 1, StorefrontRules.MaxPageSize);
                var offset = int.TryParse(cursor, out var parsed) && parsed > 0 ? parsed : 0;

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    select o.id, o.number, o.status, o.payment_status, o.fulfilment, c.phone, c.name,
                           o.total, o.created_at
                    from orders o
                    join customers c on c.tenant_id = o.tenant_id and c.id = o.customer_id
                    where o.tenant_id = @tenantId
                      and (@status::text is null or o.status = @status::text)
                    order by o.created_at desc, o.id
                    limit @take offset @offset
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@status", (object?)status ?? DBNull.Value);
                command.Parameters.AddWithValue("@take", take + 1);
                command.Parameters.AddWithValue("@offset", offset);

                var items = new List<OrderListItem>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    items.Add(new OrderListItem(
                        reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                        reader.GetString(4), reader.GetString(5),
                        reader.IsDBNull(6) ? null : reader.GetString(6),
                        reader.GetDecimal(7), reader.GetDateTime(8)));
                }

                string? next = null;
                if (items.Count > take)
                {
                    items.RemoveAt(items.Count - 1);
                    next = (offset + take).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return new OrderPage(items, next);
            },
            cancellationToken);

    public Task<StoreResult<OrderDetail>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                var detail = await LoadDetailAsync(connection, transaction, id, ct);
                return detail is null
                    ? StoreResult<OrderDetail>.NotFound("no such order")
                    : StoreResult<OrderDetail>.Ok(detail);
            },
            cancellationToken);

    // ---- what the shop does with an order ----

    /// <summary>
    /// Moves an order one step, if that step is legal from where it is. The state change is a
    /// conditional update, so two people pressing the same button change it once, and the
    /// stock side effects follow from the state that actually moved.
    /// </summary>
    public Task<StoreResult<OrderDetail>> TransitionAsync(
        Guid id,
        string to,
        string? note,
        bool sellable,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                if (!OrderStatus.All.Contains(to, StringComparer.Ordinal))
                {
                    return StoreResult<OrderDetail>.Rejected(
                        $"status must be one of: {string.Join(", ", OrderStatus.All)}");
                }

                var current = await LoadDetailAsync(connection, transaction, id, ct);
                if (current is null)
                {
                    return StoreResult<OrderDetail>.NotFound("no such order");
                }

                if (!OrderStatus.NextFrom(current.Status).Contains(to, StringComparer.Ordinal))
                {
                    return StoreResult<OrderDetail>.Conflict(
                        $"an order that is {current.Status} cannot become {to}");
                }

                await using (var move = connection.CreateCommand())
                {
                    move.Transaction = transaction;
                    move.CommandText = """
                        update orders set status = @to, updated_at = now()
                        where tenant_id = @tenantId and id = @id and status = @from
                        """;
                    move.Parameters.AddWithValue("@tenantId", _session.TenantId);
                    move.Parameters.AddWithValue("@id", id);
                    move.Parameters.AddWithValue("@from", current.Status);
                    move.Parameters.AddWithValue("@to", to);
                    if (await move.ExecuteNonQueryAsync(ct) == 0)
                    {
                        return StoreResult<OrderDetail>.Conflict("the order changed while it was being updated");
                    }
                }

                switch (to)
                {
                    case OrderStatus.Shipped:
                        await _inventory.ConsumeHoldsAsync("order", id, actorUserId, ct);
                        break;

                    case OrderStatus.Cancelled:
                        await _inventory.ReleaseHoldsAsync("order", id, actorUserId, ct);
                        break;

                    case OrderStatus.Delivered when current.PaymentMethod == PaymentMethods.CashOnDelivery:
                        await using (var paid = connection.CreateCommand())
                        {
                            paid.Transaction = transaction;
                            paid.CommandText = """
                                update orders set payment_status = 'paid', updated_at = now()
                                where tenant_id = @tenantId and id = @id
                                """;
                            paid.Parameters.AddWithValue("@tenantId", _session.TenantId);
                            paid.Parameters.AddWithValue("@id", id);
                            await paid.ExecuteNonQueryAsync(ct);
                        }

                        break;

                    case OrderStatus.Returned when sellable:
                    {
                        // Only stock that came back in a state worth selling goes back on the
                        // shelf; a damaged return is a write-off, and this station does not
                        // pretend to know which it is unless the shop says so.
                        //
                        // The branch is the one the order's stock came off, read from its own
                        // holds: a shop that opens a second online branch between the sale and
                        // the return must not have the stock land on a shelf it never left.
                        var returnBranch = await OrderBranchAsync(connection, transaction, id, ct);
                        if (returnBranch is null)
                        {
                            return StoreResult<OrderDetail>.Conflict(
                                "the order has no stock history, so there is no branch to return it to");
                        }

                        foreach (var item in current.Items)
                        {
                            await _inventory.ReturnStockAsync(
                                returnBranch.Value, item.VariantId, item.Quantity, "order", id, actorUserId, ct);
                        }

                        break;
                    }
                }

                // The sales ledger records the money fact, not the stock fact. A delivered order
                // earns the goods amount, a return takes the same amount back off the month it
                // returns in, and the delivery fee is never part of it. The rows are written in
                // this transaction, so an order cannot move without its ledger entry.
                switch (to)
                {
                    case OrderStatus.Delivered:
                        await SalesLedger.AppendAsync(
                            connection, transaction, _session.TenantId, id, SalesLedgerKinds.Sale,
                            current.Subtotal - current.Discount, ct);
                        break;

                    case OrderStatus.Returned:
                        await SalesLedger.AppendAsync(
                            connection, transaction, _session.TenantId, id, SalesLedgerKinds.Return,
                            current.Subtotal - current.Discount, ct);
                        break;
                }

                await EventAsync(connection, transaction, id, to, CatalogRules.Trimmed(note), actorUserId, ct);
                await AuditAsync(connection, transaction, actorUserId, AuditActions.OrderStatusChanged, id,
                    new { from = current.Status, to, sellable }, ct);

                return StoreResult<OrderDetail>.Ok((await LoadDetailAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    /// <summary>
    /// Marks an order paid. Only an unpaid order moves, and only once: a second press is a
    /// 409 rather than a second payment.
    /// </summary>
    public Task<StoreResult<OrderDetail>> MarkPaidAsync(
        Guid id,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        _db.InTenantAsync(
            async (connection, transaction, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    update orders set payment_status = 'paid', updated_at = now()
                    where tenant_id = @tenantId and id = @id and payment_status = 'unpaid'
                      and status <> 'cancelled'
                    """;
                command.Parameters.AddWithValue("@tenantId", _session.TenantId);
                command.Parameters.AddWithValue("@id", id);
                if (await command.ExecuteNonQueryAsync(ct) == 0)
                {
                    var existing = await LoadDetailAsync(connection, transaction, id, ct);
                    if (existing is null)
                    {
                        return StoreResult<OrderDetail>.NotFound("no such order");
                    }

                    // A cancelled order is not paid: its stock went back on the shelf, and a
                    // payment recorded against it would say the shop sold something it did not.
                    return existing.Status == OrderStatus.Cancelled
                        ? StoreResult<OrderDetail>.Conflict("the order was cancelled and cannot be marked paid")
                        : StoreResult<OrderDetail>.Conflict($"the order is already {existing.PaymentStatus}");
                }

                await EventAsync(connection, transaction, id, "paid", null, actorUserId, ct);
                await AuditAsync(connection, transaction, actorUserId, AuditActions.OrderStatusChanged, id,
                    new { paymentStatus = "paid" }, ct);

                return StoreResult<OrderDetail>.Ok((await LoadDetailAsync(connection, transaction, id, ct))!);
            },
            cancellationToken);

    // ---- helpers ----

    private sealed record PricedCart(List<CartQuoteLine> Lines, decimal Subtotal, string? Error);

    /// <summary>The branch an order's stock was held at, read from the order's own holds.</summary>
    private async Task<Guid?> OrderBranchAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select branch_id from reservations
            where tenant_id = @tenantId and ref_type = 'order' and ref_id = @orderId
            group by branch_id
            order by count(*) desc, branch_id
            limit 1
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@orderId", orderId);
        return await command.ExecuteScalarAsync(cancellationToken) is Guid branchId ? branchId : null;
    }

    /// <summary>
    /// The server's prices, from the catalog, for the ids the client sent. A variant that is
    /// gone, inactive, or belongs to a product that is not for sale is refused rather than
    /// dropped, because an order that quietly loses a line is worse than one that fails.
    /// </summary>
    private async Task<PricedCart> PriceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        List<CartLineInput>? items,
        CancellationToken cancellationToken)
    {
        if (items is null || items.Count == 0)
        {
            return new PricedCart([], 0m, "the order is empty");
        }

        if (items.Count > StorefrontRules.MaxItemsPerOrder)
        {
            return new PricedCart([], 0m, $"an order has at most {StorefrontRules.MaxItemsPerOrder} lines");
        }

        var wanted = new Dictionary<Guid, int>();
        foreach (var item in items)
        {
            if (item.VariantId is not { } variantId)
            {
                return new PricedCart([], 0m, "every line needs a variantId");
            }

            if (item.Quantity is not { } quantity || quantity <= 0 || quantity > 999)
            {
                return new PricedCart([], 0m, "every line needs a quantity between 1 and 999");
            }

            wanted[variantId] = wanted.TryGetValue(variantId, out var already) ? already + quantity : quantity;
        }

        var lines = new List<CartQuoteLine>();
        var subtotal = 0m;

        foreach (var (variantId, quantity) in wanted)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                select v.price, p.name_ar,
                       coalesce((select string_agg(ov.value, ' / ' order by o.sort)
                                  from variant_option_values l
                                  join product_option_values ov on ov.tenant_id = l.tenant_id and ov.id = l.option_value_id
                                  join product_options o on o.tenant_id = ov.tenant_id and o.id = ov.option_id
                                  where l.tenant_id = v.tenant_id and l.variant_id = v.id), ''),
                       coalesce((select s.on_hand - s.reserved - b.safety_reserve
                                  from stock s
                                  join branches b on b.tenant_id = s.tenant_id and b.id = s.branch_id
                                  where s.tenant_id = v.tenant_id and s.variant_id = v.id
                                    and b.is_online and b.is_active), 0)
                from variants v
                join products p on p.tenant_id = v.tenant_id and p.id = v.product_id
                where v.tenant_id = @tenantId and v.id = @variantId
                  and v.is_active and p.status = 'active'
                """;
            command.Parameters.AddWithValue("@tenantId", _session.TenantId);
            command.Parameters.AddWithValue("@variantId", variantId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new PricedCart([], 0m, "one of the products is no longer for sale");
            }

            var price = reader.GetDecimal(0);
            var name = reader.GetString(1);
            var values = reader.GetString(2);
            var available = reader.GetInt32(3) >= quantity;
            var label = values.Length == 0 ? name : $"{name} - {values}";

            lines.Add(new CartQuoteLine(variantId, label, price, quantity, price * quantity, available));
            subtotal += price * quantity;
        }

        return new PricedCart(lines, subtotal, null);
    }

    private async Task<(decimal Fee, string? Error)> ShippingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string fulfilment,
        string? governorate,
        CancellationToken cancellationToken)
    {
        if (fulfilment == Fulfilments.Pickup)
        {
            await using var profile = connection.CreateCommand();
            profile.Transaction = transaction;
            profile.CommandText = "select pickup_enabled from store_profile where tenant_id = @tenantId";
            profile.Parameters.AddWithValue("@tenantId", _session.TenantId);
            var enabled = await profile.ExecuteScalarAsync(cancellationToken);
            return enabled is true ? (0m, null) : (0m, "this shop does not offer pickup");
        }

        var name = CatalogRules.Trimmed(governorate);
        if (name is null)
        {
            return (0m, "a delivery order needs a governorate");
        }

        await using var zone = connection.CreateCommand();
        zone.Transaction = transaction;
        zone.CommandText = """
            select fee from shipping_zones
            where tenant_id = @tenantId and lower(governorate) = lower(@governorate) and is_active
            """;
        zone.Parameters.AddWithValue("@tenantId", _session.TenantId);
        zone.Parameters.AddWithValue("@governorate", name);
        var fee = await zone.ExecuteScalarAsync(cancellationToken);
        return fee is decimal found ? (found, null) : (0m, "this shop does not deliver to that governorate");
    }

    private async Task<Guid?> OnlineBranchAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // One branch answers, and always the same one: a shop that has several branches
        // online sells from its main branch, and a test or a shop that renames its branches
        // still gets one deterministic answer instead of whichever row came back first.
        command.CommandText = """
            select id from branches
            where tenant_id = @tenantId and is_online and is_active
            order by (name = 'Main') desc, created_at, id
            limit 1
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        return await command.ExecuteScalarAsync(cancellationToken) as Guid?;
    }

    private async Task<Guid> UpsertCustomerAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string phone,
        string? name,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into customers (tenant_id, id, phone, name)
            values (@tenantId, @id, @phone, @name)
            on conflict (tenant_id, phone)
            do update set name = coalesce(excluded.name, customers.name)
            returning id
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@id", Guid.NewGuid());
        command.Parameters.AddWithValue("@phone", phone);
        command.Parameters.AddWithValue("@name", (object?)CatalogRules.Trimmed(name) ?? DBNull.Value);
        return (Guid)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The order number, from a counter the database increments atomically.</summary>
    private async Task<string> NextNumberAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into tenant_counters (tenant_id, name, value)
            values (@tenantId, 'order_number', 1001)
            on conflict (tenant_id, name)
            do update set value = tenant_counters.value + 1
            returning value
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        var value = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        return "B-" + value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// One phone at a time. The advisory lock is transaction-scoped, so the open-order count
    /// and the insert that follows cannot be interleaved with another request from the same
    /// phone, and it releases by itself when the transaction ends.
    /// </summary>
    private async Task LockPhoneAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string phone,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select pg_advisory_xact_lock(hashtext(@key))";
        command.Parameters.AddWithValue("@key", $"{_session.TenantId}:{phone}");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<StoreOrderView?> ExistingOrderAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            select number, status, subtotal, shipping_fee, discount, total, payment_method, payment_status,
                   fulfilment, expires_at
            from orders
            where tenant_id = @tenantId and idempotency_key = @key
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@key", idempotencyKey);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new StoreOrderView(
            reader.GetString(0), reader.GetString(1), reader.GetDecimal(2), reader.GetDecimal(3),
            reader.GetDecimal(4), reader.GetDecimal(5), reader.GetString(6), reader.GetString(7),
            reader.GetString(8), null, reader.IsDBNull(9) ? null : reader.GetDateTime(9));
    }

    private async Task<OrderDetail?> LoadDetailAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid id,
        CancellationToken cancellationToken)
    {
        Guid customerId;
        string number, status, paymentStatus, paymentMethod, fulfilment, phone;
        string? customerName, address;
        decimal subtotal, shippingFee, discount, total;
        DateTime createdAt;
        DateTime? expiresAt;

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                select o.number, o.status, o.payment_status, o.payment_method, o.fulfilment,
                       o.address::text, o.subtotal, o.shipping_fee, o.discount, o.total, o.created_at,
                       o.expires_at, c.phone, c.name, o.customer_id
                from orders o
                join customers c on c.tenant_id = o.tenant_id and c.id = o.customer_id
                where o.tenant_id = @tenantId and o.id = @id
                """;
            command.Parameters.AddWithValue("@tenantId", _session.TenantId);
            command.Parameters.AddWithValue("@id", id);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            number = reader.GetString(0);
            status = reader.GetString(1);
            paymentStatus = reader.GetString(2);
            paymentMethod = reader.GetString(3);
            fulfilment = reader.GetString(4);
            address = reader.IsDBNull(5) ? null : reader.GetString(5);
            subtotal = reader.GetDecimal(6);
            shippingFee = reader.GetDecimal(7);
            discount = reader.GetDecimal(8);
            total = reader.GetDecimal(9);
            createdAt = reader.GetDateTime(10);
            expiresAt = reader.IsDBNull(11) ? null : reader.GetDateTime(11);
            phone = reader.GetString(12);
            customerName = reader.IsDBNull(13) ? null : reader.GetString(13);
            customerId = reader.GetGuid(14);
        }

        var items = new List<OrderItemView>();
        await using (var item = connection.CreateCommand())
        {
            item.Transaction = transaction;
            item.CommandText = """
                select variant_id, name_snapshot, unit_price, quantity from order_items
                where tenant_id = @tenantId and order_id = @id
                order by name_snapshot
                """;
            item.Parameters.AddWithValue("@tenantId", _session.TenantId);
            item.Parameters.AddWithValue("@id", id);

            await using var reader = await item.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var price = reader.GetDecimal(2);
                var quantity = reader.GetInt32(3);
                items.Add(new OrderItemView(reader.GetGuid(0), reader.GetString(1), price, quantity, price * quantity));
            }
        }

        var events = new List<OrderEventView>();
        await using (var history = connection.CreateCommand())
        {
            history.Transaction = transaction;
            history.CommandText = """
                select kind, note, actor_user_id, created_at from order_events
                where tenant_id = @tenantId and order_id = @id
                order by created_at, id
                """;
            history.Parameters.AddWithValue("@tenantId", _session.TenantId);
            history.Parameters.AddWithValue("@id", id);

            await using var reader = await history.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                events.Add(new OrderEventView(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetGuid(2),
                    reader.GetDateTime(3)));
            }
        }

        _ = customerId;
        return new OrderDetail(
            id, number, status, paymentStatus, paymentMethod, fulfilment,
            address is null ? null : JsonDocument.Parse(address).RootElement.Clone(),
            phone, customerName, items, subtotal, shippingFee, discount, total, createdAt, expiresAt, events);
    }

    private async Task EventAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid orderId,
        string kind,
        string? note,
        Guid? actorUserId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into order_events (tenant_id, order_id, kind, note, actor_user_id)
            values (@tenantId, @orderId, @kind, @note, @actorUserId)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@orderId", orderId);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@note", (object?)note ?? DBNull.Value);
        command.Parameters.AddWithValue("@actorUserId", (object?)actorUserId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid? actorUserId,
        string action,
        Guid targetId,
        object details,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            insert into audit_logs (tenant_id, actor_user_id, action, target_type, target_id, details)
            values (@tenantId, @actorUserId, @action, 'order', @targetId, @details::jsonb)
            """;
        command.Parameters.AddWithValue("@tenantId", _session.TenantId);
        command.Parameters.AddWithValue("@actorUserId", (object?)actorUserId ?? DBNull.Value);
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@targetId", targetId);
        command.Parameters.AddWithValue("@details", JsonSerializer.Serialize(details));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}

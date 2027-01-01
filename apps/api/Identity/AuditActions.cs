namespace Bdaey.Api.Identity;

/// <summary>
/// The action names written to audit_logs. A constant rather than a free string, so the
/// trail can be queried and so a typo cannot invent a new action.
/// </summary>
public static class AuditActions
{
    public const string UserCreated = "user.created";

    public const string UserUpdated = "user.updated";

    public const string UserPasswordReset = "user.password_reset";

    public const string PasswordChanged = "auth.password_changed";

    /// <summary>A wrong current password on the change-password endpoint. Kept, not rolled back.</summary>
    public const string PasswordChangeFailed = "auth.password_change_failed";

    /// <summary>A password set through a reset link, by whoever held the link.</summary>
    public const string PasswordReset = "auth.password_reset";

    /// <summary>An owner clearing a lockout.</summary>
    public const string UserUnlocked = "user.unlocked";

    public const string CategoryCreated = "catalog.category_created";

    public const string CategoryUpdated = "catalog.category_updated";

    public const string ProductCreated = "catalog.product_created";

    public const string ProductUpdated = "catalog.product_updated";

    public const string VariantUpdated = "catalog.variant_updated";

    public const string ImageAdded = "catalog.image_added";

    public const string ImageRemoved = "catalog.image_removed";

    public const string ProductsImported = "catalog.products_imported";

    public const string BranchCreated = "inventory.branch_created";

    public const string BranchUpdated = "inventory.branch_updated";

    public const string StockReceived = "inventory.stock_received";

    public const string StockAdjusted = "inventory.stock_adjusted";

    public const string TransferCreated = "inventory.transfer_created";

    public const string TransferSent = "inventory.transfer_sent";

    public const string TransferReceived = "inventory.transfer_received";

    public const string TransferCancelled = "inventory.transfer_cancelled";

    public const string CountApplied = "inventory.count_applied";

    public const string StoreProfileUpdated = "store.profile_updated";

    public const string StoreFaceUpdated = "store.face_updated";

    public const string StoreAssetUploaded = "store.asset_uploaded";

    public const string StoreSectionsUpdated = "store.sections_updated";

    /// <summary>A page's tree was replaced by the builder.</summary>
    public const string StorePageUpdated = "store.page_updated";

    public const string ShippingZoneUpdated = "store.shipping_zone_updated";

    public const string ShippingZoneDeleted = "store.shipping_zone_deleted";

    public const string PhoneBlocked = "store.phone_blocked";

    public const string PhoneUnblocked = "store.phone_unblocked";

    public const string OrderPlaced = "order.placed";

    public const string OrderStatusChanged = "order.status_changed";

    public const string OrderExpired = "order.expired";
}

/// <summary>What an audit row points at.</summary>
public static class AuditTargets
{
    public const string User = "user";

    public const string Category = "category";

    public const string Product = "product";

    public const string Branch = "branch";

    public const string Store = "store";

    public const string Order = "order";
}

/// <summary>Claim types this application adds to the authenticated principal.</summary>
public static class IdentityClaims
{
    /// <summary>"true" while the account must change its password before doing anything else.</summary>
    public const string MustChangePassword = "bdaey:must_change_password";
}

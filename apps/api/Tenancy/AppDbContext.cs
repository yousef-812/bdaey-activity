using Bdaey.Api.Billing;
using Bdaey.Api.Catalog;
using Bdaey.Api.Inventory;
using Bdaey.Api.Storefront;
using Bdaey.Api.Identity;
using Bdaey.Api.Pages;
using Bdaey.Api.Leaving;
using Bdaey.Api.Onboarding;
using Bdaey.Api.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// One database, one context. tenant_settings, users and sessions carry TenantId and
/// are protected by row level security, enabled and forced in their migrations
/// together with a policy on app.tenant_id (tenant_settings_isolation, users_isolation,
/// sessions_isolation). tenants and domains have no row level security: bdaey_app holds
/// SELECT only on them, which is what resolving a host to a tenant needs and nothing
/// more. The app user is never the table owner and has no BYPASSRLS, so the policy is
/// the isolation boundary.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<TenantDomain> Domains => Set<TenantDomain>();

    public DbSet<TenantSetting> TenantSettings => Set<TenantSetting>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    // The catalog: what the shop sells.
    // The page builder: every page is a tree of nodes the shop's owner arranges.
    public DbSet<PageNode> PageNodes => Set<PageNode>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductOption> ProductOptions => Set<ProductOption>();

    public DbSet<ProductOptionValue> ProductOptionValues => Set<ProductOptionValue>();

    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();

    public DbSet<VariantOptionValue> VariantOptionValues => Set<VariantOptionValue>();

    public DbSet<VariantCost> VariantCosts => Set<VariantCost>();

    public DbSet<ProductImage> ProductImages => Set<ProductImage>();

    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();

    // The inventory: what is where, and every change that made it so.
    public DbSet<Branch> Branches => Set<Branch>();

    public DbSet<Stock> Stock => Set<Stock>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<Reservation> Reservations => Set<Reservation>();

    public DbSet<Receipt> Receipts => Set<Receipt>();

    public DbSet<ReceiptLine> ReceiptLines => Set<ReceiptLine>();

    public DbSet<Transfer> Transfers => Set<Transfer>();

    public DbSet<TransferLine> TransferLines => Set<TransferLine>();

    public DbSet<StockCount> StockCounts => Set<StockCount>();

    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();

    // The storefront and its orders.
    public DbSet<StoreProfile> StoreProfiles => Set<StoreProfile>();

    public DbSet<HomeSection> HomeSections => Set<HomeSection>();

    public DbSet<HomeSectionItem> HomeSectionItems => Set<HomeSectionItem>();

    public DbSet<ShippingZone> ShippingZones => Set<ShippingZone>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<BlockedPhone> BlockedPhones => Set<BlockedPhone>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    public DbSet<OrderEvent> OrderEvents => Set<OrderEvent>();

    // What the online shop sold, append only: a refund is a second row, never an edit.
    public DbSet<SalesLedgerEntry> SalesLedgerEntries => Set<SalesLedgerEntry>();

    public DbSet<TenantCounter> TenantCounters => Set<TenantCounter>();

    // The platform administration's tables. They belong to no tenant, they carry no
    // tenant id and they have no row level security: what protects them is the grant,
    // because bdaey_app has no privilege on any of them. They are mapped here only so
    // the migration is generated from one model.
    public DbSet<PlatformAdmin> PlatformAdmins => Set<PlatformAdmin>();

    public DbSet<PlatformSession> PlatformSessions => Set<PlatformSession>();

    public DbSet<PlatformRecoveryCode> PlatformRecoveryCodes => Set<PlatformRecoveryCode>();

    public DbSet<PlatformAuditLog> PlatformAuditLogs => Set<PlatformAuditLog>();

    // The coupons the platform hands out. Platform table like the administrators above: no
    // tenant to scope one to, no grant for the application role, and reached only through the
    // platform connection - the screen that issues them, and the signup form that spends one.
    public DbSet<Coupon> Coupons => Set<Coupon>();

    // The people who asked to join. Platform table for the same reason as the coupons above:
    // the platform role writes the public submission and reads the list.
    public DbSet<Enquiry> Enquiries => Set<Enquiry>();

    // A shop asking to be deleted. Platform table: the platform is who acts on it, and the
    // tenant id on the row is how the shop sees its own request.
    public DbSet<DeletionRequest> DeletionRequests => Set<DeletionRequest>();
    // Billing and platform operations: the services the platform sells, what a tenant owes,
    // the money that arrived, what the platform spends, and the support and feedback tables.
    public DbSet<Service> Services => Set<Service>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<Payment> Payments => Set<Payment>();
public DbSet<ServicePrice> ServicePrices => Set<ServicePrice>();

    // The commercial terms, one row per month they take effect. Platform table, like the
    // price list it replaces: no tenant to scope it to, protected by the grant.
    public DbSet<BillingVersion> BillingVersions => Set<BillingVersion>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<Expense> Expenses => Set<Expense>();

    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();

    public DbSet<Feedback> Feedback => Set<Feedback>();

    // Tenant tables: which services this shop may use, and what it used.
    public DbSet<TenantService> TenantServices => Set<TenantService>();

    // The services a shop may use, each with the period it is paid to. Tenant table: the
    // application role reads it and only the platform writes it, so a shop cannot grant
    // itself a service, and the gate refuses anything not granted or past its grace.
    public DbSet<Entitlement> Entitlements => Set<Entitlement>();

    public DbSet<UsageRecord> UsageRecords => Set<UsageRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(e =>
        {
            e.ToTable("tenants", table => table.HasCheckConstraint(
                "CK_tenants_status", "status IN ('active', 'read_only', 'suspended', 'closed')"));
            e.HasKey(t => t.Id);
            e.Property(t => t.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(t => t.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(t => t.Status).HasColumnName("status").HasMaxLength(50).IsRequired();
            e.Property(t => t.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<TenantDomain>(e =>
        {
            e.ToTable("domains");
            e.HasKey(d => d.Host);
            e.Property(d => d.Host).HasColumnName("host").HasMaxLength(255);
            e.Property(d => d.TenantId).HasColumnName("tenant_id");
            e.Property(d => d.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(d => d.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => d.TenantId).HasDatabaseName("ix_domains_tenant_id");
        });

        modelBuilder.Entity<TenantSetting>(e =>
        {
            e.ToTable("tenant_settings");
            e.HasKey(s => new { s.TenantId, s.Key });
            e.Property(s => s.TenantId).HasColumnName("tenant_id");
            e.Property(s => s.Key).HasColumnName("key").HasMaxLength(100);
            e.Property(s => s.Value).HasColumnName("value").HasColumnType("jsonb");
            e.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(s => s.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("users", table =>
            {
                table.HasCheckConstraint("CK_users_email_lowercase", "email = lower(btrim(email))");
                table.HasCheckConstraint("CK_users_role", "role IN ('owner', 'cashier', 'orders')");
                table.HasCheckConstraint("CK_users_failed_login_count", "failed_login_count >= 0");
            });
            e.HasKey(u => new { u.TenantId, u.Id });
            e.Property(u => u.TenantId).HasColumnName("tenant_id");
            e.Property(u => u.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(u => u.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
            e.Property(u => u.PasswordHash).HasColumnName("password_hash").IsRequired();
            e.Property(u => u.Role).HasColumnName("role").HasMaxLength(20).IsRequired();
            e.Property(u => u.DisplayName).HasColumnName("display_name").HasMaxLength(200);
            e.Property(u => u.MustChangePassword).HasColumnName("must_change_password").HasDefaultValue(false);
            e.Property(u => u.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(u => u.FailedLoginCount).HasColumnName("failed_login_count").HasDefaultValue(0);
            e.Property(u => u.LockedUntil).HasColumnName("locked_until");
            e.Property(u => u.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(u => u.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(u => new { u.TenantId, u.Email })
                .IsUnique()
                .HasDatabaseName("ux_users_tenant_id_email");
        });

        modelBuilder.Entity<Session>(e =>
        {
            e.ToTable("sessions", table =>
            {
                table.HasCheckConstraint("CK_sessions_token_hash_length", "octet_length(token_hash) = 32");
                table.HasCheckConstraint("CK_sessions_expires_after_created", "expires_at > created_at");
            });
            e.HasKey(s => new { s.TenantId, s.TokenHash });
            e.Property(s => s.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(s => s.Ip).HasColumnName("ip").HasColumnType("inet");
            e.Property(s => s.UserAgent).HasColumnName("user_agent").HasMaxLength(300);
            e.HasIndex(s => new { s.TenantId, s.Id }).IsUnique().HasDatabaseName("ux_sessions_tenant_id_id");
            e.Property(s => s.TenantId).HasColumnName("tenant_id");
            e.Property(s => s.TokenHash).HasColumnName("token_hash").HasColumnType("bytea").IsRequired();
            e.Property(s => s.UserId).HasColumnName("user_id");
            e.Property(s => s.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(s => s.LastSeenAt).HasColumnName("last_seen_at").HasDefaultValueSql("now()");
            e.Property(s => s.ExpiresAt).HasColumnName("expires_at");
            // Composite key on purpose: a session row can only ever point at a user of
            // its own tenant, so a cross-tenant binding is rejected by the database.
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(s => new { s.TenantId, s.UserId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.TenantId, s.UserId })
                .HasDatabaseName("ix_sessions_tenant_id_user_id");
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs", table =>
            {
                table.HasCheckConstraint("CK_audit_logs_action", "action <> ''");
                table.HasCheckConstraint("CK_audit_logs_target_type", "target_type <> ''");
            });
            e.HasKey(a => new { a.TenantId, a.Id });
            e.Property(a => a.TenantId).HasColumnName("tenant_id");
            e.Property(a => a.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(a => a.ActorUserId).HasColumnName("actor_user_id");
            e.Property(a => a.Action).HasColumnName("action").HasMaxLength(100).IsRequired();
            e.Property(a => a.TargetType).HasColumnName("target_type").HasMaxLength(50).IsRequired();
            e.Property(a => a.TargetId).HasColumnName("target_id");
            e.Property(a => a.Details).HasColumnName("details").HasColumnType("jsonb").IsRequired();
            e.Property(a => a.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(a => a.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => new { a.TenantId, a.CreatedAt })
                .IsDescending(false, true)
                .HasDatabaseName("ix_audit_logs_tenant_id_created_at");
        });

        modelBuilder.Entity<PasswordResetToken>(e =>
        {
            e.ToTable("password_reset_tokens", table =>
            {
                table.HasCheckConstraint(
                    "CK_password_reset_tokens_token_hash_length", "octet_length(token_hash) = 32");
                table.HasCheckConstraint(
                    "CK_password_reset_tokens_expires_after_created", "expires_at > created_at");
            });
            e.HasKey(t => new { t.TenantId, t.Id });
            e.Property(t => t.TenantId).HasColumnName("tenant_id");
            e.Property(t => t.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(t => t.UserId).HasColumnName("user_id");
            e.Property(t => t.TokenHash).HasColumnName("token_hash").HasColumnType("bytea").IsRequired();
            e.Property(t => t.CreatedByPlatform).HasColumnName("created_by_platform").HasDefaultValue(false);
            e.Property(t => t.ExpiresAt).HasColumnName("expires_at");
            e.Property(t => t.UsedAt).HasColumnName("used_at");
            // One unused token per user. Two administrators asking for a link at the same
            // moment must not leave two working links, and this partial index is what makes
            // the database refuse the second one.
            e.HasIndex(t => new { t.TenantId, t.UserId })
                .HasFilter("used_at is null")
                .IsUnique()
                .HasDatabaseName("ix_password_reset_tokens_tenant_id_user_id");
            e.Property(t => t.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            // Composite, so a token row can only ever point at a user of its own tenant.
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(t => new { t.TenantId, t.UserId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(t => new { t.TenantId, t.TokenHash })
                .IsUnique()
                .HasDatabaseName("ux_password_reset_tokens_tenant_id_token_hash");
        });


        // ---- catalog ----
        // Every table is a tenant table: the key is (tenant_id, id), and every reference
        // is composite so a row can only ever point at another row of the same tenant.
        modelBuilder.Entity<Category>(e =>
        {
            e.ToTable("categories", table => table.HasCheckConstraint(
                "CK_categories_slug", "slug = lower(btrim(slug))"));
            e.HasKey(c => new { c.TenantId, c.Id });
            e.Property(c => c.TenantId).HasColumnName("tenant_id");
            e.Property(c => c.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(c => c.ParentId).HasColumnName("parent_id");
            e.Property(c => c.NameAr).HasColumnName("name_ar").HasMaxLength(200).IsRequired();
            e.Property(c => c.NameEn).HasColumnName("name_en").HasMaxLength(200);
            e.Property(c => c.Slug).HasColumnName("slug").HasMaxLength(120).IsRequired();
            e.Property(c => c.Sort).HasColumnName("sort").HasDefaultValue(0);
            e.Property(c => c.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(c => c.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Category>().WithMany()
                .HasForeignKey(c => new { c.TenantId, c.ParentId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.TenantId, c.Slug }).IsUnique().HasDatabaseName("ux_categories_tenant_id_slug");
            e.HasIndex(c => new { c.TenantId, c.ParentId, c.Sort }).HasDatabaseName("ix_categories_tenant_id_parent_id");
        });

        modelBuilder.Entity<Product>(e =>
        {
            e.ToTable("products", table =>
            {
                table.HasCheckConstraint("CK_products_status", "status IN ('draft', 'active', 'archived')");
                table.HasCheckConstraint("CK_products_slug", "slug = lower(btrim(slug))");
                table.HasCheckConstraint("CK_products_version", "version >= 1");
            });
            e.HasKey(p => new { p.TenantId, p.Id });
            e.Property(p => p.TenantId).HasColumnName("tenant_id");
            e.Property(p => p.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(p => p.CategoryId).HasColumnName("category_id");
            e.Property(p => p.NameAr).HasColumnName("name_ar").HasMaxLength(200).IsRequired();
            e.Property(p => p.NameEn).HasColumnName("name_en").HasMaxLength(200);
            e.Property(p => p.Slug).HasColumnName("slug").HasMaxLength(120).IsRequired();
            e.Property(p => p.DescriptionAr).HasColumnName("description_ar").HasColumnType("text");
            e.Property(p => p.DescriptionEn).HasColumnName("description_en").HasColumnType("text");
            e.Property(p => p.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(p => p.Version).HasColumnName("version").HasDefaultValue(1);
            e.Property(p => p.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Category>().WithMany()
                .HasForeignKey(p => new { p.TenantId, p.CategoryId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(p => new { p.TenantId, p.Slug }).IsUnique().HasDatabaseName("ux_products_tenant_id_slug");
            e.HasIndex(p => new { p.TenantId, p.Status, p.UpdatedAt }).HasDatabaseName("ix_products_tenant_id_status");
            e.HasIndex(p => new { p.TenantId, p.CategoryId }).HasDatabaseName("ix_products_tenant_id_category_id");
        });

        modelBuilder.Entity<ProductOption>(e =>
        {
            e.ToTable("product_options");
            e.HasKey(o => new { o.TenantId, o.Id });
            e.Property(o => o.TenantId).HasColumnName("tenant_id");
            e.Property(o => o.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(o => o.ProductId).HasColumnName("product_id");
            e.Property(o => o.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
            e.Property(o => o.Sort).HasColumnName("sort").HasDefaultValue(0);
            e.HasOne<Product>().WithMany()
                .HasForeignKey(o => new { o.TenantId, o.ProductId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(o => new { o.TenantId, o.ProductId, o.Name }).IsUnique()
                .HasDatabaseName("ux_product_options_tenant_id_product_id_name");
        });

        modelBuilder.Entity<ProductOptionValue>(e =>
        {
            e.ToTable("product_option_values");
            e.HasKey(v => new { v.TenantId, v.Id });
            e.Property(v => v.TenantId).HasColumnName("tenant_id");
            e.Property(v => v.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(v => v.OptionId).HasColumnName("option_id");
            e.Property(v => v.Value).HasColumnName("value").HasMaxLength(100).IsRequired();
            e.Property(v => v.Sort).HasColumnName("sort").HasDefaultValue(0);
            e.HasOne<ProductOption>().WithMany()
                .HasForeignKey(v => new { v.TenantId, v.OptionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => new { v.TenantId, v.OptionId, v.Value }).IsUnique()
                .HasDatabaseName("ux_product_option_values_tenant_id_option_id_value");
        });

        modelBuilder.Entity<ProductVariant>(e =>
        {
            e.ToTable("variants", table =>
            {
                table.HasCheckConstraint("CK_variants_price", "price >= 0");
                table.HasCheckConstraint("CK_variants_compare_at_price", "compare_at_price is null or compare_at_price >= 0");
                table.HasCheckConstraint("CK_variants_sku", "sku = btrim(sku) and sku <> ''");
            });
            e.HasKey(v => new { v.TenantId, v.Id });
            e.Property(v => v.TenantId).HasColumnName("tenant_id");
            e.Property(v => v.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(v => v.ProductId).HasColumnName("product_id");
            e.Property(v => v.Sku).HasColumnName("sku").HasMaxLength(64).IsRequired();
            e.Property(v => v.Barcode).HasColumnName("barcode").HasMaxLength(64);
            e.Property(v => v.Price).HasColumnName("price").HasColumnType("numeric(12,2)");
            e.Property(v => v.CompareAtPrice).HasColumnName("compare_at_price").HasColumnType("numeric(12,2)");
            e.Property(v => v.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(v => v.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Product>().WithMany()
                .HasForeignKey(v => new { v.TenantId, v.ProductId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => new { v.TenantId, v.Sku }).IsUnique().HasDatabaseName("ux_variants_tenant_id_sku");
            e.HasIndex(v => new { v.TenantId, v.Barcode }).IsUnique()
                .HasFilter("barcode is not null")
                .HasDatabaseName("ux_variants_tenant_id_barcode");
            e.HasIndex(v => new { v.TenantId, v.ProductId }).HasDatabaseName("ix_variants_tenant_id_product_id");
        });

        modelBuilder.Entity<VariantOptionValue>(e =>
        {
            e.ToTable("variant_option_values");
            e.HasKey(l => new { l.TenantId, l.VariantId, l.OptionValueId });
            e.Property(l => l.TenantId).HasColumnName("tenant_id");
            e.Property(l => l.VariantId).HasColumnName("variant_id");
            e.Property(l => l.OptionValueId).HasColumnName("option_value_id");
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.VariantId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductOptionValue>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.OptionValueId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VariantCost>(e =>
        {
            e.ToTable("variant_costs", table => table.HasCheckConstraint("CK_variant_costs_cost", "cost >= 0"));
            e.HasKey(c => new { c.TenantId, c.VariantId });
            e.Property(c => c.TenantId).HasColumnName("tenant_id");
            e.Property(c => c.VariantId).HasColumnName("variant_id");
            e.Property(c => c.Cost).HasColumnName("cost").HasColumnType("numeric(12,2)");
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(c => new { c.TenantId, c.VariantId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductImage>(e =>
        {
            e.ToTable("product_images", table => table.HasCheckConstraint(
                "CK_product_images_bytes", "bytes > 0"));
            e.HasKey(i => new { i.TenantId, i.Id });
            e.Property(i => i.TenantId).HasColumnName("tenant_id");
            e.Property(i => i.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(i => i.ProductId).HasColumnName("product_id");
            e.Property(i => i.ObjectKey).HasColumnName("object_key").HasMaxLength(300).IsRequired();
            e.Property(i => i.Sort).HasColumnName("sort").HasDefaultValue(0);
            e.Property(i => i.Bytes).HasColumnName("bytes");
            e.Property(i => i.Width).HasColumnName("width");
            e.Property(i => i.Height).HasColumnName("height");
            e.Property(i => i.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Product>().WithMany()
                .HasForeignKey(i => new { i.TenantId, i.ProductId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(i => new { i.TenantId, i.ObjectKey }).IsUnique()
                .HasDatabaseName("ux_product_images_tenant_id_object_key");
            e.HasIndex(i => new { i.TenantId, i.ProductId, i.Sort }).HasDatabaseName("ix_product_images_tenant_id_product_id");
        });

        modelBuilder.Entity<ImportJob>(e =>
        {
            e.ToTable("import_jobs", table => table.HasCheckConstraint(
                "CK_import_jobs_status", "status IN ('dry_run', 'applied', 'failed')"));
            e.HasKey(j => new { j.TenantId, j.Id });
            e.Property(j => j.TenantId).HasColumnName("tenant_id");
            e.Property(j => j.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(j => j.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(j => j.Rows).HasColumnName("rows");
            e.Property(j => j.Errors).HasColumnName("errors").HasColumnType("jsonb").IsRequired();
            e.Property(j => j.CreatedBy).HasColumnName("created_by");
            e.Property(j => j.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(j => j.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany()
                .HasForeignKey(j => new { j.TenantId, j.CreatedBy })
                .OnDelete(DeleteBehavior.SetNull);
        });


        // ---- inventory ----
        modelBuilder.Entity<Branch>(e =>
        {
            e.ToTable("branches", table => table.HasCheckConstraint(
                "CK_branches_safety_reserve", "safety_reserve >= 0"));
            e.HasKey(b => new { b.TenantId, b.Id });
            e.Property(b => b.TenantId).HasColumnName("tenant_id");
            e.Property(b => b.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(b => b.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
            e.Property(b => b.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(b => b.IsOnline).HasColumnName("is_online").HasDefaultValue(false);
            e.Property(b => b.SafetyReserve).HasColumnName("safety_reserve").HasDefaultValue(1);
            e.Property(b => b.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(b => b.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(b => new { b.TenantId, b.Name }).IsUnique().HasDatabaseName("ux_branches_tenant_id_name");
            // One online branch per tenant: the shop's web orders all come from one place.
            e.HasIndex(b => b.TenantId).IsUnique().HasFilter("is_online")
                .HasDatabaseName("ux_branches_tenant_id_online");
        });

        modelBuilder.Entity<Stock>(e =>
        {
            e.ToTable("stock", table =>
            {
                table.HasCheckConstraint("CK_stock_reserved", "reserved >= 0");
            });
            e.HasKey(s => new { s.TenantId, s.BranchId, s.VariantId });
            e.Property(s => s.TenantId).HasColumnName("tenant_id");
            e.Property(s => s.BranchId).HasColumnName("branch_id");
            e.Property(s => s.VariantId).HasColumnName("variant_id");
            e.Property(s => s.OnHand).HasColumnName("on_hand").HasDefaultValue(0);
            e.Property(s => s.Reserved).HasColumnName("reserved").HasDefaultValue(0);
            e.Property(s => s.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(s => new { s.TenantId, s.BranchId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(s => new { s.TenantId, s.VariantId })
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(s => new { s.TenantId, s.VariantId }).HasDatabaseName("ix_stock_tenant_id_variant_id");
        });

        modelBuilder.Entity<StockMovement>(e =>
        {
            e.ToTable("stock_movements", table =>
            {
                table.HasCheckConstraint("CK_stock_movements_delta", "delta <> 0");
                table.HasCheckConstraint(
                    "CK_stock_movements_kind",
                    "kind IN ('receive', 'sale', 'return', 'transfer_out', 'transfer_in', 'count', 'adjust')");
                table.HasCheckConstraint("CK_stock_movements_unit_cost", "unit_cost is null or unit_cost >= 0");
            });
            e.HasKey(m => new { m.TenantId, m.Id });
            e.Property(m => m.TenantId).HasColumnName("tenant_id");
            e.Property(m => m.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(m => m.BranchId).HasColumnName("branch_id");
            e.Property(m => m.VariantId).HasColumnName("variant_id");
            e.Property(m => m.Delta).HasColumnName("delta");
            e.Property(m => m.Kind).HasColumnName("kind").HasMaxLength(20).IsRequired();
            e.Property(m => m.RefType).HasColumnName("ref_type").HasMaxLength(30);
            e.Property(m => m.RefId).HasColumnName("ref_id");
            e.Property(m => m.UnitCost).HasColumnName("unit_cost").HasColumnType("numeric(12,2)");
            e.Property(m => m.Note).HasColumnName("note").HasColumnType("text");
            e.Property(m => m.ActorUserId).HasColumnName("actor_user_id");
            e.Property(m => m.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(m => new { m.TenantId, m.BranchId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(m => new { m.TenantId, m.VariantId })
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(m => new { m.TenantId, m.CreatedAt, m.Id }).HasDatabaseName("ix_stock_movements_tenant_id_created_at");
            e.HasIndex(m => new { m.TenantId, m.BranchId, m.VariantId }).HasDatabaseName("ix_stock_movements_tenant_id_branch_id_variant_id");
        });

        modelBuilder.Entity<Reservation>(e =>
        {
            e.ToTable("reservations", table =>
            {
                table.HasCheckConstraint("CK_reservations_quantity", "quantity > 0");
                table.HasCheckConstraint(
                    "CK_reservations_status",
                    "status IN ('held', 'consumed', 'released')");
            });
            e.HasKey(r => new { r.TenantId, r.Id });
            e.Property(r => r.TenantId).HasColumnName("tenant_id");
            e.Property(r => r.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(r => r.BranchId).HasColumnName("branch_id");
            e.Property(r => r.VariantId).HasColumnName("variant_id");
            e.Property(r => r.Quantity).HasColumnName("quantity");
            e.Property(r => r.RefType).HasColumnName("ref_type").HasMaxLength(30);
            e.Property(r => r.RefId).HasColumnName("ref_id");
            e.Property(r => r.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(r => r.ExpiresAt).HasColumnName("expires_at");
            e.Property(r => r.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(r => new { r.TenantId, r.BranchId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(r => new { r.TenantId, r.VariantId })
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(r => new { r.TenantId, r.Status }).HasDatabaseName("ix_reservations_tenant_id_status");
        });

        modelBuilder.Entity<Receipt>(e =>
        {
            e.ToTable("receipts");
            e.HasKey(r => new { r.TenantId, r.Id });
            e.Property(r => r.TenantId).HasColumnName("tenant_id");
            e.Property(r => r.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(r => r.BranchId).HasColumnName("branch_id");
            e.Property(r => r.Note).HasColumnName("note").HasColumnType("text");
            e.Property(r => r.CreatedBy).HasColumnName("created_by");
            e.Property(r => r.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(r => r.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(200);
            e.Property(r => r.IdempotencyHash).HasColumnName("idempotency_hash").HasMaxLength(64);
            e.HasIndex(r => new { r.TenantId, r.IdempotencyKey })
                .HasDatabaseName("ux_receipts_tenant_id_idempotency_key")
                .HasFilter("idempotency_key IS NOT NULL")
                .IsUnique();
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(r => new { r.TenantId, r.BranchId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReceiptLine>(e =>
        {
            e.ToTable("receipt_lines", table =>
            {
                table.HasCheckConstraint("CK_receipt_lines_quantity", "quantity > 0");
                table.HasCheckConstraint("CK_receipt_lines_unit_cost", "unit_cost is null or unit_cost >= 0");
            });
            e.HasKey(l => new { l.TenantId, l.Id });
            e.Property(l => l.TenantId).HasColumnName("tenant_id");
            e.Property(l => l.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(l => l.ReceiptId).HasColumnName("receipt_id");
            e.Property(l => l.VariantId).HasColumnName("variant_id");
            e.Property(l => l.Quantity).HasColumnName("quantity");
            e.Property(l => l.UnitCost).HasColumnName("unit_cost").HasColumnType("numeric(12,2)");
            e.HasOne<Receipt>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.ReceiptId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.VariantId })
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<Transfer>(e =>
        {
            e.ToTable("transfers", table =>
            {
                table.HasCheckConstraint(
                    "CK_transfers_status",
                    "status IN ('draft', 'sent', 'received', 'cancelled')");
                table.HasCheckConstraint("CK_transfers_branches", "from_branch_id <> to_branch_id");
            });
            e.HasKey(t => new { t.TenantId, t.Id });
            e.Property(t => t.TenantId).HasColumnName("tenant_id");
            e.Property(t => t.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(t => t.FromBranchId).HasColumnName("from_branch_id");
            e.Property(t => t.ToBranchId).HasColumnName("to_branch_id");
            e.Property(t => t.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(t => t.CreatedBy).HasColumnName("created_by");
            e.Property(t => t.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(t => t.SentAt).HasColumnName("sent_at");
            e.Property(t => t.ReceivedAt).HasColumnName("received_at");
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(t => new { t.TenantId, t.FromBranchId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(t => new { t.TenantId, t.ToBranchId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TransferLine>(e =>
        {
            e.ToTable("transfer_lines", table => table.HasCheckConstraint(
                "CK_transfer_lines_quantity", "quantity > 0"));
            e.HasKey(l => new { l.TenantId, l.Id });
            e.Property(l => l.TenantId).HasColumnName("tenant_id");
            e.Property(l => l.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(l => l.TransferId).HasColumnName("transfer_id");
            e.Property(l => l.VariantId).HasColumnName("variant_id");
            e.Property(l => l.Quantity).HasColumnName("quantity");
            e.HasOne<Transfer>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.TransferId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.VariantId })
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<StockCount>(e =>
        {
            e.ToTable("stock_counts", table => table.HasCheckConstraint(
                "CK_stock_counts_status", "status IN ('open', 'applied', 'cancelled')"));
            e.HasKey(c => new { c.TenantId, c.Id });
            e.Property(c => c.TenantId).HasColumnName("tenant_id");
            e.Property(c => c.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(c => c.BranchId).HasColumnName("branch_id");
            e.Property(c => c.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(c => c.CreatedBy).HasColumnName("created_by");
            e.Property(c => c.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(c => c.AppliedAt).HasColumnName("applied_at");
            e.HasOne<Branch>().WithMany()
                .HasForeignKey(c => new { c.TenantId, c.BranchId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockCountLine>(e =>
        {
            e.ToTable("stock_count_lines", table => table.HasCheckConstraint(
                "CK_stock_count_lines_counted", "counted >= 0"));
            e.HasKey(l => new { l.TenantId, l.Id });
            e.Property(l => l.TenantId).HasColumnName("tenant_id");
            e.Property(l => l.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(l => l.CountId).HasColumnName("count_id");
            e.Property(l => l.VariantId).HasColumnName("variant_id");
            e.Property(l => l.Counted).HasColumnName("counted");
            e.Property(l => l.OnHandAtScan).HasColumnName("on_hand_at_scan");
            e.Property(l => l.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<StockCount>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.CountId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(l => new { l.TenantId, l.VariantId })
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(l => new { l.TenantId, l.CountId, l.VariantId }).IsUnique()
                .HasDatabaseName("ux_stock_count_lines_tenant_id_count_id_variant_id");
        });


        // ---- storefront and orders ----
        modelBuilder.Entity<StoreProfile>(e =>
        {
            e.ToTable("store_profile", table => table.HasCheckConstraint("CK_store_profile_name", "name <> ''"));
            e.HasKey(p => p.TenantId);
            e.Property(p => p.TenantId).HasColumnName("tenant_id");
            e.Property(p => p.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(p => p.LogoKey).HasColumnName("logo_key").HasMaxLength(300);
            e.Property(p => p.Colors).HasColumnName("colors").HasColumnType("jsonb").IsRequired();
            e.Property(p => p.Whatsapp).HasColumnName("whatsapp").HasMaxLength(20);
            e.Property(p => p.PaymentInstructions).HasColumnName("payment_instructions").HasColumnType("text");
            e.Property(p => p.ReturnPolicy).HasColumnName("return_policy").HasColumnType("text");
            e.Property(p => p.PickupEnabled).HasColumnName("pickup_enabled").HasDefaultValue(false);
            e.Property(p => p.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HomeSection>(e =>
        {
            e.ToTable("home_sections", table =>
            {
                table.HasCheckConstraint("CK_home_sections_kind", "kind IN ('horizontal', 'grid')");
                table.HasCheckConstraint("CK_home_sections_source", "source IN ('manual', 'best_sellers', 'category')");
            });
            e.HasKey(s => new { s.TenantId, s.Id });
            e.Property(s => s.TenantId).HasColumnName("tenant_id");
            e.Property(s => s.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(s => s.Kind).HasColumnName("kind").HasMaxLength(20).IsRequired();
            e.Property(s => s.Source).HasColumnName("source").HasMaxLength(20).IsRequired();
            e.Property(s => s.Title).HasColumnName("title").HasMaxLength(200);
            e.Property(s => s.Sort).HasColumnName("sort").HasDefaultValue(0);
            e.Property(s => s.Config).HasColumnName("config").HasColumnType("jsonb").IsRequired();
            e.Property(s => s.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HomeSectionItem>(e =>
        {
            e.ToTable("home_section_items");
            e.HasKey(i => new { i.TenantId, i.SectionId, i.ProductId });
            e.Property(i => i.TenantId).HasColumnName("tenant_id");
            e.Property(i => i.SectionId).HasColumnName("section_id");
            e.Property(i => i.ProductId).HasColumnName("product_id");
            e.Property(i => i.Sort).HasColumnName("sort").HasDefaultValue(0);
            e.HasOne<HomeSection>().WithMany()
                .HasForeignKey(i => new { i.TenantId, i.SectionId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Product>().WithMany()
                .HasForeignKey(i => new { i.TenantId, i.ProductId })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShippingZone>(e =>
        {
            e.ToTable("shipping_zones", table => table.HasCheckConstraint("CK_shipping_zones_fee", "fee >= 0"));
            e.HasKey(z => new { z.TenantId, z.Id });
            e.Property(z => z.TenantId).HasColumnName("tenant_id");
            e.Property(z => z.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(z => z.Governorate).HasColumnName("governorate").HasMaxLength(120).IsRequired();
            e.Property(z => z.Fee).HasColumnName("fee").HasColumnType("numeric(12,2)");
            e.Property(z => z.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.HasOne<Tenant>().WithMany().HasForeignKey(z => z.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(z => new { z.TenantId, z.Governorate }).IsUnique()
                .HasDatabaseName("ux_shipping_zones_tenant_id_governorate");
        });

        modelBuilder.Entity<Customer>(e =>
        {
            e.ToTable("customers", table => table.HasCheckConstraint(
                "CK_customers_phone", "phone ~ '^01[0125][0-9]{8}$'"));
            e.HasKey(c => new { c.TenantId, c.Id });
            e.Property(c => c.TenantId).HasColumnName("tenant_id");
            e.Property(c => c.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(c => c.Phone).HasColumnName("phone").HasMaxLength(11).IsRequired();
            e.Property(c => c.Name).HasColumnName("name").HasMaxLength(200);
            e.Property(c => c.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.TenantId, c.Phone }).IsUnique().HasDatabaseName("ux_customers_tenant_id_phone");
        });

        modelBuilder.Entity<BlockedPhone>(e =>
        {
            e.ToTable("blocked_phones");
            e.HasKey(b => new { b.TenantId, b.Phone });
            e.Property(b => b.TenantId).HasColumnName("tenant_id");
            e.Property(b => b.Phone).HasColumnName("phone").HasMaxLength(11).IsRequired();
            e.Property(b => b.Reason).HasColumnName("reason").HasMaxLength(300);
            e.Property(b => b.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(b => b.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Order>(e =>
        {
            e.ToTable("orders", table =>
            {
                table.HasCheckConstraint(
                    "CK_orders_status",
                    "status IN ('pending', 'confirmed', 'shipped', 'delivered', 'returned', 'cancelled')");
                table.HasCheckConstraint("CK_orders_fulfilment", "fulfilment IN ('delivery', 'pickup')");
                table.HasCheckConstraint("CK_orders_payment_method", "payment_method IN ('cod', 'transfer')");
                table.HasCheckConstraint("CK_orders_payment_status", "payment_status IN ('unpaid', 'paid', 'refunded')");
                table.HasCheckConstraint(
                    "CK_orders_money",
                    "subtotal >= 0 and shipping_fee >= 0 and discount >= 0 and total >= 0");
            });
            e.HasKey(o => new { o.TenantId, o.Id });
            e.Property(o => o.TenantId).HasColumnName("tenant_id");
            e.Property(o => o.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(o => o.Number).HasColumnName("number").HasMaxLength(30).IsRequired();
            e.Property(o => o.CustomerId).HasColumnName("customer_id");
            e.Property(o => o.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(o => o.Fulfilment).HasColumnName("fulfilment").HasMaxLength(20).IsRequired();
            e.Property(o => o.Address).HasColumnName("address").HasColumnType("jsonb");
            e.Property(o => o.Subtotal).HasColumnName("subtotal").HasColumnType("numeric(12,2)");
            e.Property(o => o.ShippingFee).HasColumnName("shipping_fee").HasColumnType("numeric(12,2)");
            e.Property(o => o.Discount).HasColumnName("discount").HasColumnType("numeric(12,2)");
            e.Property(o => o.Total).HasColumnName("total").HasColumnType("numeric(12,2)");
            e.Property(o => o.PaymentMethod).HasColumnName("payment_method").HasMaxLength(20).IsRequired();
            e.Property(o => o.PaymentStatus).HasColumnName("payment_status").HasMaxLength(20).IsRequired();
            e.Property(o => o.TrackingHash).HasColumnName("tracking_hash").HasMaxLength(64).IsRequired();
            e.Property(o => o.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);
            e.Property(o => o.ExpiresAt).HasColumnName("expires_at");
            e.Property(o => o.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(o => o.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(o => o.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Customer>().WithMany()
                .HasForeignKey(o => new { o.TenantId, o.CustomerId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(o => new { o.TenantId, o.Number }).IsUnique().HasDatabaseName("ux_orders_tenant_id_number");
            e.HasIndex(o => new { o.TenantId, o.IdempotencyKey }).IsUnique()
                .HasFilter("idempotency_key is not null")
                .HasDatabaseName("ux_orders_tenant_id_idempotency_key");
            e.HasIndex(o => new { o.TenantId, o.Status, o.CreatedAt }).HasDatabaseName("ix_orders_tenant_id_status");
            e.HasIndex(o => new { o.TenantId, o.CustomerId }).HasDatabaseName("ix_orders_tenant_id_customer_id");
        });

        modelBuilder.Entity<OrderItem>(e =>
        {
            e.ToTable("order_items", table =>
            {
                table.HasCheckConstraint("CK_order_items_quantity", "quantity > 0");
                table.HasCheckConstraint("CK_order_items_unit_price", "unit_price >= 0");
            });
            e.HasKey(i => new { i.TenantId, i.Id });
            e.Property(i => i.TenantId).HasColumnName("tenant_id");
            e.Property(i => i.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(i => i.OrderId).HasColumnName("order_id");
            e.Property(i => i.VariantId).HasColumnName("variant_id");
            e.Property(i => i.NameSnapshot).HasColumnName("name_snapshot").HasMaxLength(400).IsRequired();
            e.Property(i => i.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(12,2)");
            e.Property(i => i.Quantity).HasColumnName("quantity");
            e.HasOne<Order>().WithMany()
                .HasForeignKey(i => new { i.TenantId, i.OrderId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProductVariant>().WithMany()
                .HasForeignKey(i => new { i.TenantId, i.VariantId })
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrderEvent>(e =>
        {
            e.ToTable("order_events");
            e.HasKey(v => new { v.TenantId, v.Id });
            e.Property(v => v.TenantId).HasColumnName("tenant_id");
            e.Property(v => v.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(v => v.OrderId).HasColumnName("order_id");
            e.Property(v => v.Kind).HasColumnName("kind").HasMaxLength(30).IsRequired();
            e.Property(v => v.Note).HasColumnName("note").HasColumnType("text");
            e.Property(v => v.ActorUserId).HasColumnName("actor_user_id");
            e.Property(v => v.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Order>().WithMany()
                .HasForeignKey(v => new { v.TenantId, v.OrderId })
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => new { v.TenantId, v.OrderId, v.CreatedAt })
                .HasDatabaseName("ix_order_events_tenant_id_order_id");
        });

        modelBuilder.Entity<TenantCounter>(e =>
        {
            e.ToTable("tenant_counters", table => table.HasCheckConstraint("CK_tenant_counters_value", "value >= 0"));
            e.HasKey(c => new { c.TenantId, c.Name });
            e.Property(c => c.TenantId).HasColumnName("tenant_id");
            e.Property(c => c.Name).HasColumnName("name").HasMaxLength(40).IsRequired();
            e.Property(c => c.Value).HasColumnName("value").HasDefaultValue(0);
            e.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Service>(e =>
        {
            e.ToTable("services", table =>
            {
                table.HasCheckConstraint("CK_services_code", "code <> ''");
            });
            e.HasKey(s => s.Code);
            e.Property(s => s.Code).HasColumnName("code").HasMaxLength(50).IsRequired();
            e.Property(s => s.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(s => s.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(s => s.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });


        modelBuilder.Entity<Subscription>(e =>
        {
            e.ToTable("subscriptions", table =>
            {
                table.HasCheckConstraint("CK_subscriptions_cycle", "cycle IN ('monthly', 'yearly')");
                table.HasCheckConstraint("CK_subscriptions_status", "status IN ('active', 'past_due', 'cancelled')");
                table.HasCheckConstraint("CK_subscriptions_period", "period_end > period_start");
            });
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(s => s.SubjectTenantId).HasColumnName("subject_tenant_id");
            e.Property(s => s.ServiceCode).HasColumnName("service_code").HasMaxLength(50).IsRequired();
            e.Property(s => s.Cycle).HasColumnName("cycle").HasMaxLength(20).IsRequired();
            e.Property(s => s.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(s => s.PeriodStart).HasColumnName("period_start");
            e.Property(s => s.PeriodEnd).HasColumnName("period_end");
            e.Property(s => s.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(s => new { s.SubjectTenantId, s.ServiceCode }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(s => s.SubjectTenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Service>().WithMany().HasForeignKey(s => s.ServiceCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Invoice>(e =>
        {
            e.ToTable("invoices", table =>
            {
                table.HasCheckConstraint("CK_invoices_total", "total >= 0");
                table.HasCheckConstraint("CK_invoices_status", "status IN ('open', 'paid', 'void')");
            });
            e.HasKey(i => i.Id);
            e.Property(i => i.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(i => i.Number).HasColumnName("number").HasMaxLength(40).IsRequired();
            e.Property(i => i.SubjectTenantId).HasColumnName("subject_tenant_id");
            e.Property(i => i.Lines).HasColumnName("lines").HasColumnType("jsonb").IsRequired();
            e.Property(i => i.Total).HasColumnName("total").HasColumnType("numeric(12,2)");
            e.Property(i => i.DueAt).HasColumnName("due_at");
            e.Property(i => i.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(i => i.IssuedAt).HasColumnName("issued_at").HasDefaultValueSql("now()");
            e.Property(i => i.RemindedAt).HasColumnName("reminded_at");
            e.Property(i => i.PaidAt).HasColumnName("paid_at");
            e.Property(i => i.BillingVersionId).HasColumnName("billing_version_id");
            e.Property(i => i.PeriodMonth).HasColumnName("period_month").HasColumnType("date");
            e.HasIndex(i => new { i.SubjectTenantId, i.PeriodMonth }).IsUnique()
                .HasFilter("period_month IS NOT NULL");
            e.HasIndex(i => i.Number).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(i => i.SubjectTenantId).OnDelete(DeleteBehavior.Cascade);
        });

// A price is a row per month, not a column that is overwritten: an invoice that was
        // issued at a figure keeps that figure after the next price change.
        modelBuilder.Entity<ServicePrice>(e =>
        {
            e.ToTable("service_prices", table =>
            {
                table.HasCheckConstraint("CK_service_prices_month", "date_part('day', effective_month) = 1");
                table.HasCheckConstraint(
                    "CK_service_prices_price",
                    "coalesce(monthly_price, 0) >= 0 and coalesce(yearly_price, 0) >= 0");
            });
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(p => p.ServiceCode).HasColumnName("service_code").HasMaxLength(50).IsRequired();
            e.Property(p => p.MonthlyPrice).HasColumnName("monthly_price").HasColumnType("numeric(12,2)");
            e.Property(p => p.YearlyPrice).HasColumnName("yearly_price").HasColumnType("numeric(12,2)");
            e.Property(p => p.EffectiveMonth).HasColumnName("effective_month").HasColumnType("date");
            e.Property(p => p.CreatedBy).HasColumnName("created_by");
            e.Property(p => p.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(p => new { p.ServiceCode, p.EffectiveMonth }).IsUnique();
            e.HasOne<Service>().WithMany().HasForeignKey(p => p.ServiceCode).OnDelete(DeleteBehavior.Restrict);
        });

        // One row per shop that has to be told, so the delivery state is a fact we can show
        // and the reminder cannot go out twice for the same version.
        modelBuilder.Entity<Notification>(e =>
        {
            e.ToTable("notifications", table =>
            {
                table.HasCheckConstraint(
                    "CK_notifications_kind",
                    "kind in ('price_change_announced', 'price_change_reminder')");
                table.HasCheckConstraint("CK_notifications_channel", "channel in ('in_app')");
            });
            e.HasKey(n => n.Id);
            e.Property(n => n.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(n => n.SubjectTenantId).HasColumnName("subject_tenant_id");
            e.Property(n => n.Kind).HasColumnName("kind").HasMaxLength(40).IsRequired();
            e.Property(n => n.Channel).HasColumnName("channel").HasMaxLength(20).IsRequired();
            e.Property(n => n.ServiceCode).HasColumnName("service_code").HasMaxLength(50);
            e.Property(n => n.PriceVersionId).HasColumnName("price_version_id");
            e.Property(n => n.EffectiveMonth).HasColumnName("effective_month").HasColumnType("date");
            e.Property(n => n.Body).HasColumnName("body").HasColumnType("text").IsRequired();
            e.Property(n => n.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(n => n.ReadAt).HasColumnName("read_at");
            e.HasIndex(n => new { n.SubjectTenantId, n.Kind, n.PriceVersionId }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(n => n.SubjectTenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ServicePrice>().WithMany().HasForeignKey(n => n.PriceVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Payment>(e =>
        {
            e.ToTable("payments", table =>
            {
                table.HasCheckConstraint("CK_payments_amount", "amount > 0");
                table.HasCheckConstraint("CK_payments_method", "method IN ('cash', 'bank_transfer', 'wallet')");
            });
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(p => p.InvoiceId).HasColumnName("invoice_id");
            e.Property(p => p.Method).HasColumnName("method").HasMaxLength(20).IsRequired();
            e.Property(p => p.Reference).HasColumnName("reference").HasMaxLength(120).IsRequired();
            e.Property(p => p.Amount).HasColumnName("amount").HasColumnType("numeric(12,2)");
            e.Property(p => p.ConfirmedBy).HasColumnName("confirmed_by");
            e.Property(p => p.At).HasColumnName("at").HasDefaultValueSql("now()");
            e.HasIndex(p => new { p.Method, p.Reference }).IsUnique();
            e.HasOne<Invoice>().WithMany().HasForeignKey(p => p.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Expense>(e =>
        {
            e.ToTable("expenses", table => table.HasCheckConstraint("CK_expenses_amount", "amount > 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(x => x.Category).HasColumnName("category").HasMaxLength(50).IsRequired();
            e.Property(x => x.Description).HasColumnName("description").HasMaxLength(300).IsRequired();
            e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(12,2)");
            e.Property(x => x.IncurredOn).HasColumnName("incurred_on");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<Ticket>(e =>
        {
            e.ToTable("tickets", table => table.HasCheckConstraint("CK_tickets_status", "status IN ('open', 'pending', 'closed')"));
            e.HasKey(t => t.Id);
            e.Property(t => t.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(t => t.SubjectTenantId).HasColumnName("subject_tenant_id");
            e.Property(t => t.Subject).HasColumnName("subject").HasMaxLength(200).IsRequired();
            e.Property(t => t.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(t => t.OpenedBy).HasColumnName("opened_by");
            e.Property(t => t.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(t => t.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(t => t.SubjectTenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TicketMessage>(e =>
        {
            e.ToTable("ticket_messages", table => table.HasCheckConstraint("CK_ticket_messages_author", "author_kind IN ('tenant', 'platform')"));
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(m => m.TicketId).HasColumnName("ticket_id");
            e.Property(m => m.AuthorKind).HasColumnName("author_kind").HasMaxLength(20).IsRequired();
            e.Property(m => m.AuthorId).HasColumnName("author_id");
            e.Property(m => m.Body).HasColumnName("body").HasColumnType("text").IsRequired();
            e.Property(m => m.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Ticket>().WithMany().HasForeignKey(m => m.TicketId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Feedback>(e =>
        {
            e.ToTable("feedback", table => table.HasCheckConstraint("CK_feedback_rating", "rating IS NULL OR (rating BETWEEN 1 AND 5)"));
            e.HasKey(f => f.Id);
            e.Property(f => f.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(f => f.SubjectTenantId).HasColumnName("subject_tenant_id");
            e.Property(f => f.Rating).HasColumnName("rating");
            e.Property(f => f.Body).HasColumnName("body").HasColumnType("text").IsRequired();
            e.Property(f => f.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(f => f.SubjectTenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TenantService>(e =>
        {
            e.ToTable("tenant_services", table => table.HasCheckConstraint("CK_tenant_services_code", "service_code <> ''"));
            e.HasKey(s => new { s.TenantId, s.ServiceCode });
            e.Property(s => s.TenantId).HasColumnName("tenant_id");
            e.Property(s => s.ServiceCode).HasColumnName("service_code").HasMaxLength(50).IsRequired();
            e.Property(s => s.Enabled).HasColumnName("enabled").HasDefaultValue(false);
            e.Property(s => s.Quota).HasColumnName("quota").HasColumnType("jsonb").IsRequired();
            e.Property(s => s.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(s => s.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UsageRecord>(e =>
        {
            e.ToTable("usage_records", table => table.HasCheckConstraint("CK_usage_records_quantity", "quantity >= 0"));
            e.HasKey(u => new { u.TenantId, u.Day, u.Metric });
            e.Property(u => u.TenantId).HasColumnName("tenant_id");
            e.Property(u => u.Day).HasColumnName("day");
            e.Property(u => u.Metric).HasColumnName("metric").HasMaxLength(50).IsRequired();
            e.Property(u => u.Quantity).HasColumnName("quantity").HasDefaultValue(0L);
            e.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        // The services a shop may use, each with the period it is paid to and the grace that
        // was frozen when that period was billed. Expiry is per service, so one late service
        // stops while the rest of the shop keeps working.
        modelBuilder.Entity<Entitlement>(e =>
        {
            e.ToTable("entitlements", table =>
            {
                table.HasCheckConstraint("CK_entitlements_code", "service_code <> ''");
                table.HasCheckConstraint("CK_entitlements_quantity", "quantity >= 0");
                table.HasCheckConstraint("CK_entitlements_state", "state IN ('granted', 'revoked')");
                table.HasCheckConstraint("CK_entitlements_grace", "grace_days IS NULL OR grace_days >= 0");
            });
            e.HasKey(x => new { x.TenantId, x.ServiceCode });
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.ServiceCode).HasColumnName("service_code").HasMaxLength(50).IsRequired();
            e.Property(x => x.Quantity).HasColumnName("quantity").HasDefaultValue(1);
            e.Property(x => x.PeriodEnd).HasColumnName("period_end");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.GraceDays).HasColumnName("grace_days");
            e.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasDefaultValue("granted").IsRequired();
            e.Property(x => x.GrantedBy).HasColumnName("granted_by");
            e.Property(x => x.GrantedAt).HasColumnName("granted_at").HasDefaultValueSql("now()");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        // The commercial terms, one row per month they take effect. A change is a new row,
        // never an edit, so a month already invoiced still has the row that priced it.
        modelBuilder.Entity<BillingVersion>(e =>
        {
            e.ToTable("billing_versions", table =>
            {
                table.HasCheckConstraint("CK_billing_versions_month", "date_part('day', effective_month) = 1");
                table.HasCheckConstraint(
                    "CK_billing_versions_amounts",
                    "base_monthly_price >= 0 and commission_rate_percent >= 0"
                    + " and extra_branch_monthly_price >= 0 and facebook_monthly_price >= 0");
                table.HasCheckConstraint(
                    "CK_billing_versions_grace", "online_grace_days >= 0 and offline_grace_days >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(x => x.EffectiveMonth).HasColumnName("effective_month").HasColumnType("date");
            e.Property(x => x.BaseMonthlyPrice).HasColumnName("base_monthly_price").HasColumnType("numeric(12,2)");
            e.Property(x => x.CommissionRatePercent).HasColumnName("commission_rate_percent").HasColumnType("numeric(5,2)");
            e.Property(x => x.ExtraBranchMonthlyPrice).HasColumnName("extra_branch_monthly_price").HasColumnType("numeric(12,2)");
            e.Property(x => x.FacebookMonthlyPrice).HasColumnName("facebook_monthly_price").HasColumnType("numeric(12,2)");
            e.Property(x => x.OnlineGraceDays).HasColumnName("online_grace_days");
            e.Property(x => x.OfflineGraceDays).HasColumnName("offline_grace_days");
            e.Property(x => x.CreatedBy).HasColumnName("created_by");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(x => x.EffectiveMonth).IsUnique();
        });

        // What the online shop sold, one row per fact. Append only: a refund is a second row,
        // so a month can be recomputed later and come out the same.
        modelBuilder.Entity<SalesLedgerEntry>(e =>
        {
            e.ToTable("sales_ledger", table =>
            {
                table.HasCheckConstraint("CK_sales_ledger_kind", "kind IN ('sale', 'return', 'void')");
                table.HasCheckConstraint("CK_sales_ledger_amount", "amount >= 0");
            });
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.OrderId).HasColumnName("order_id");
            e.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(20).IsRequired();
            e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(12,2)");
            e.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasDefaultValueSql("now()");
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeletionRequest>(e =>
        {
            e.ToTable("deletion_requests", table =>
            {
                table.HasCheckConstraint(
                    "CK_deletion_requests_status", "status IN ('pending', 'withdrawn', 'handled')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(x => x.TenantId).HasColumnName("subject_tenant_id");
            e.Property(x => x.RequestedBy).HasColumnName("requested_by");
            e.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("pending");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(x => x.TenantId)
                .IsUnique()
                .HasFilter("status = 'pending'")
                .HasDatabaseName("ux_deletion_requests_pending");
            e.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_deletion_requests_created_at");
        });

        modelBuilder.Entity<Enquiry>(e =>
        {
            e.ToTable("enquiries", table =>
            {
                table.HasCheckConstraint(
                    "CK_enquiries_shop_name", "char_length(btrim(shop_name)) between 1 and 120");
                table.HasCheckConstraint(
                    "CK_enquiries_owner_name", "char_length(btrim(owner_name)) between 1 and 120");
                table.HasCheckConstraint("CK_enquiries_phone", "char_length(phone) between 8 and 16");
                table.HasCheckConstraint("CK_enquiries_status", "status IN ('new', 'called', 'opened', 'declined')");
                table.HasCheckConstraint(
                    "CK_enquiries_discount",
                    "discount_percent is null or (discount_percent between 1 and 100)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(x => x.ShopName).HasColumnName("shop_name").HasMaxLength(120).IsRequired();
            e.Property(x => x.OwnerName).HasColumnName("owner_name").HasMaxLength(120).IsRequired();
            e.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(16).IsRequired();
            e.Property(x => x.CouponCode).HasColumnName("coupon_code").HasMaxLength(40);
            e.Property(x => x.DiscountPercent).HasColumnName("discount_percent");
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("new");
            e.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_enquiries_created_at");
        });

        modelBuilder.Entity<Coupon>(e =>
        {
            e.ToTable("coupons", table =>
            {
                table.HasCheckConstraint(
                    "CK_coupons_discount_percent", "discount_percent between 1 and 100");
                table.HasCheckConstraint("CK_coupons_max_uses", "max_uses >= 1");
                table.HasCheckConstraint("CK_coupons_used_count", "used_count >= 0 and used_count <= max_uses");
                table.HasCheckConstraint(
                    "CK_coupons_code", "code = upper(code) and char_length(code) between 3 and 40");
            });
            e.HasKey(c => c.Code);
            e.Property(c => c.Code).HasColumnName("code").HasMaxLength(40);
            e.Property(c => c.DiscountPercent).HasColumnName("discount_percent");
            e.Property(c => c.MaxUses).HasColumnName("max_uses");
            e.Property(c => c.UsedCount).HasColumnName("used_count").HasDefaultValue(0);
            e.Property(c => c.ExpiresOn).HasColumnName("expires_on");
            e.Property(c => c.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(c => c.CreatedBy).HasColumnName("created_by");
            e.Property(c => c.Note).HasColumnName("note").HasMaxLength(200);
            e.HasIndex(c => c.ExpiresOn).HasDatabaseName("ix_coupons_expires_on");
        });

        modelBuilder.Entity<PlatformAdmin>(e =>
        {
            e.ToTable("platform_admins", table => table.HasCheckConstraint(
                "CK_platform_admins_email_lowercase", "email = lower(btrim(email))"));
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
            e.Property(a => a.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
            e.HasIndex(a => a.Email).IsUnique().HasDatabaseName("ux_platform_admins_email");
            e.Property(a => a.PasswordHash).HasColumnName("password_hash").IsRequired();
            e.Property(a => a.TotpSecret).HasColumnName("totp_secret").HasColumnType("bytea");
            e.Property(a => a.TotpConfirmedAt).HasColumnName("totp_confirmed_at");
            e.Property(a => a.LastTotpStep).HasColumnName("last_totp_step");
            e.Property(a => a.FailedLoginCount).HasColumnName("failed_login_count").HasDefaultValue(0);
            e.Property(a => a.LockedUntil).HasColumnName("locked_until");


            e.Property(a => a.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            e.Property(a => a.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });

        modelBuilder.Entity<PlatformSession>(e =>
        {
            e.ToTable("platform_sessions", table => table.HasCheckConstraint(
                "CK_platform_sessions_expires_after_created", "expires_at > created_at"));
            e.HasKey(s => s.TokenHash);
            e.Property(s => s.TokenHash).HasColumnName("token_hash").HasColumnType("bytea");
            e.Property(s => s.AdminId).HasColumnName("admin_id");
            e.Property(s => s.MfaPassed).HasColumnName("mfa_passed").HasDefaultValue(false);
            e.Property(s => s.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.Property(s => s.LastSeenAt).HasColumnName("last_seen_at").HasDefaultValueSql("now()");
            e.Property(s => s.ExpiresAt).HasColumnName("expires_at");
            e.HasOne<PlatformAdmin>()
                .WithMany()
                .HasForeignKey(s => s.AdminId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => s.AdminId).HasDatabaseName("ix_platform_sessions_admin_id");
        });

        modelBuilder.Entity<PlatformRecoveryCode>(e =>
        {
            e.ToTable("platform_recovery_codes");
            e.HasKey(c => new { c.AdminId, c.CodeHash });
            e.Property(c => c.AdminId).HasColumnName("admin_id");
            e.Property(c => c.CodeHash).HasColumnName("code_hash").HasColumnType("bytea");
            e.Property(c => c.UsedAt).HasColumnName("used_at");
            e.HasOne<PlatformAdmin>()
                .WithMany()
                .HasForeignKey(c => c.AdminId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlatformAuditLog>(e =>
        {
            e.ToTable("platform_audit_logs", table =>
            {
                table.HasCheckConstraint("CK_platform_audit_logs_action", "action <> ''");
            });
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(a => a.AdminId).HasColumnName("admin_id");
            e.Property(a => a.Action).HasColumnName("action").HasMaxLength(100).IsRequired();
            e.Property(a => a.SubjectTenantId).HasColumnName("subject_tenant_id");
            e.Property(a => a.Details).HasColumnName("details").HasColumnType("jsonb").IsRequired();
            e.Property(a => a.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(a => a.CreatedAt).IsDescending().HasDatabaseName("ix_platform_audit_logs_created_at");
        });

        modelBuilder.Entity<PageNode>(e =>
        {
            e.ToTable("page_nodes", table =>
            {
                table.HasCheckConstraint("CK_page_nodes_kind", "kind in ('container', 'component')");
                table.HasCheckConstraint("CK_page_nodes_page", "page in ('home', 'product', 'listing', 'cart')");
                table.HasCheckConstraint("CK_page_nodes_sort", "sort >= 0");
            });
            e.HasKey(n => new { n.TenantId, n.Id });
            e.Property(n => n.TenantId).HasColumnName("tenant_id");
            e.Property(n => n.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(n => n.Page).HasColumnName("page").HasMaxLength(20).IsRequired();
            e.Property(n => n.ParentId).HasColumnName("parent_id");
            e.Property(n => n.Kind).HasColumnName("kind").HasMaxLength(20).IsRequired();
            e.Property(n => n.Type).HasColumnName("type").HasMaxLength(40).IsRequired();
            e.Property(n => n.Sort).HasColumnName("sort");
            e.Property(n => n.Enabled).HasColumnName("enabled").HasDefaultValue(true);
            e.Property(n => n.Settings).HasColumnName("settings").HasColumnType("jsonb").IsRequired();
            e.Property(n => n.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            e.HasIndex(n => new { n.TenantId, n.Page, n.ParentId, n.Sort })
                .HasDatabaseName("ix_page_nodes_tenant_id_page_parent_id_sort");
            e.HasOne<PageNode>()
                .WithMany()
                .HasForeignKey(n => new { n.TenantId, n.ParentId })
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
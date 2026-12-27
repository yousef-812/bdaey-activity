using Bdaey.Api.Identity;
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(e =>
        {
            e.ToTable("tenants", table => table.HasCheckConstraint(
                "CK_tenants_status", "status IN ('active', 'suspended')"));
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
    }
}

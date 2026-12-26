using Microsoft.EntityFrameworkCore;

namespace Bdaey.Api.Tenancy;

/// <summary>
/// One database, one context. tenant_settings carries TenantId and is protected by
/// row level security, enabled and forced in the InitialTenancy migration together
/// with the policy tenant_settings_isolation on app.tenant_id. tenants and domains
/// have no row level security: bdaey_app holds SELECT only on them, which is what
/// resolving a host to a tenant needs and nothing more. The app user is never the
/// table owner and has no BYPASSRLS, so the policy is the isolation boundary.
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
    }
}

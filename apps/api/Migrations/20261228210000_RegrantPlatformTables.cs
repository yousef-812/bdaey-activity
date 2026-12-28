using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <summary>
    /// The platform role's privileges, stated again.
    ///
    /// Each table's grants were written in the migration that created it, and a role that
    /// did not exist at that moment silently got nothing. The platform role is created by
    /// the database's init script, so a database initialised without it — or one where the
    /// role was dropped and recreated — ends up with a platform administration that cannot
    /// read its own table. The symptom is a 500 on the first sign-in, on a deployment that
    /// otherwise looks healthy, and no from-scratch test catches it because a fresh
    /// database has the role before it migrates.
    ///
    /// This migration re-states exactly the privileges the earlier migrations granted, and
    /// nothing wider. GRANT is idempotent, so running it on a correct database changes
    /// nothing.
    /// </summary>
    public partial class RegrantPlatformTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;
                END
                $$;

                -- Its own tables.
                GRANT SELECT, INSERT, UPDATE, DELETE ON platform_admins TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON platform_sessions TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON platform_recovery_codes TO bdaey_platform;

                -- Append only, for this role too.
                GRANT SELECT, INSERT ON platform_audit_logs TO bdaey_platform;

                -- Provisioning.
                GRANT SELECT, INSERT, UPDATE ON tenants TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON domains TO bdaey_platform;
                GRANT SELECT, INSERT ON users TO bdaey_platform;
                GRANT SELECT, INSERT ON audit_logs TO bdaey_platform;
                GRANT SELECT, INSERT ON password_reset_tokens TO bdaey_platform;
                GRANT UPDATE (used_at) ON password_reset_tokens TO bdaey_platform;

                -- What the platform sells and what a shop owes.
                GRANT SELECT, INSERT, UPDATE, DELETE ON services TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON service_prices TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON subscriptions TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON tenant_services TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON entitlements TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON billing_versions TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON invoices TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON payments TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON expenses TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON notifications TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON tickets TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON ticket_messages TO bdaey_platform;
                GRANT SELECT, INSERT, UPDATE, DELETE ON feedback TO bdaey_platform;
                GRANT SELECT, INSERT ON branches TO bdaey_platform;
                GRANT SELECT ON usage_records TO bdaey_platform;
                GRANT SELECT, INSERT, DELETE ON sales_ledger TO bdaey_platform;

                -- The invoice numbers, and which migration the schema is at.
                GRANT USAGE ON SEQUENCE invoice_number_seq TO bdaey_platform;
                GRANT SELECT ON "__EFMigrationsHistory" TO bdaey_platform;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The grants are the same ones the earlier migrations hand out; dropping them
            // here would leave a database that migrated down unable to run its own
            // administration. Nothing is revoked.
        }
    }
}

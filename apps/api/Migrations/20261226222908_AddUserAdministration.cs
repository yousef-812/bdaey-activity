using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddUserAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_users_role",
                table: "users");

            // The role list becomes owner | cashier | orders. Existing rows have to be
            // mapped before the new constraint goes on, or the constraint would fail on
            // every shop that already has an account.
            //
            // staff becomes cashier: staff held no administrative permission, and neither
            // does cashier, so nobody gains or loses access. Nothing is mapped to orders
            // because a row cannot say which of the two jobs it did.
            //
            // users is under FORCE row level security, so even the owner sees no rows
            // until app.tenant_id is set. This statement is cross-tenant by nature, so
            // FORCE is lifted for it: the policy still applies to bdaey_app, which is not
            // the table owner, and the migration runs on a connection no request shares.
            migrationBuilder.Sql(
                """
                ALTER TABLE users NO FORCE ROW LEVEL SECURITY;
                UPDATE users SET role = 'cashier' WHERE role = 'staff';
                ALTER TABLE users FORCE ROW LEVEL SECURITY;
                """);

            migrationBuilder.AddColumn<string>(
                name: "display_name",
                table: "users",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "must_change_password",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    target_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    details = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_logs", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_audit_logs_action", "action <> ''");
                    table.CheckConstraint("CK_audit_logs_target_type", "target_type <> ''");
                    table.ForeignKey(
                        name: "FK_audit_logs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_users_role",
                table: "users",
                sql: "role IN ('owner', 'cashier', 'orders')");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_tenant_id_created_at",
                table: "audit_logs",
                columns: new[] { "tenant_id", "created_at" },
                descending: new[] { false, true });

            // Row level security, the isolation policy and the application grants, the
            // same shape as users and sessions. audit_logs is the trail: the app may add
            // to it and read it, and can never change or remove a row, not even one it
            // wrote a moment ago. No UPDATE and no DELETE grant is the whole guarantee.
            migrationBuilder.Sql(
                """
                ALTER TABLE audit_logs ENABLE ROW LEVEL SECURITY;
                ALTER TABLE audit_logs FORCE ROW LEVEL SECURITY;

                CREATE POLICY audit_logs_isolation ON audit_logs
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                GRANT SELECT, INSERT ON audit_logs TO bdaey_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The policy belongs to the table dropped below.
            migrationBuilder.Sql("DROP POLICY IF EXISTS audit_logs_isolation ON audit_logs;");

            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_users_role",
                table: "users");

            migrationBuilder.DropColumn(
                name: "display_name",
                table: "users");

            migrationBuilder.DropColumn(
                name: "must_change_password",
                table: "users");

            // Going back is lossy: the old list has one non-owner role, so both cashier
            // and orders return to staff. Same FORCE lift as the forward backfill.
            migrationBuilder.Sql(
                """
                ALTER TABLE users NO FORCE ROW LEVEL SECURITY;
                UPDATE users SET role = 'staff' WHERE role IN ('cashier', 'orders');
                ALTER TABLE users FORCE ROW LEVEL SECURITY;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_users_role",
                table: "users",
                sql: "role IN ('owner', 'staff')");
        }
    }
}

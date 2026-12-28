using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEntitlementsSalesLedgerAndBillingVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "billing_version_id",
                table: "invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "billing_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    effective_month = table.Column<DateOnly>(type: "date", nullable: false),
                    base_monthly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    commission_rate_percent = table.Column<decimal>(type: "numeric(5,2)", nullable: false),
                    extra_branch_monthly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    facebook_monthly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    online_grace_days = table.Column<int>(type: "integer", nullable: false),
                    offline_grace_days = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_billing_versions", x => x.id);
                    table.CheckConstraint("CK_billing_versions_amounts", "base_monthly_price >= 0 and commission_rate_percent >= 0 and extra_branch_monthly_price >= 0 and facebook_monthly_price >= 0");
                    table.CheckConstraint("CK_billing_versions_grace", "online_grace_days >= 0 and offline_grace_days >= 0");
                    table.CheckConstraint("CK_billing_versions_month", "date_part('day', effective_month) = 1");
                });

            migrationBuilder.CreateTable(
                name: "entitlements",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    period_end = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    grace_days = table.Column<int>(type: "integer", nullable: true),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "granted"),
                    granted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    granted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entitlements", x => new { x.tenant_id, x.service_code });
                    table.CheckConstraint("CK_entitlements_code", "service_code <> ''");
                    table.CheckConstraint("CK_entitlements_grace", "grace_days IS NULL OR grace_days >= 0");
                    table.CheckConstraint("CK_entitlements_quantity", "quantity >= 0");
                    table.CheckConstraint("CK_entitlements_state", "state IN ('granted', 'revoked')");
                    table.ForeignKey(
                        name: "FK_entitlements_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_ledger",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_ledger", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_sales_ledger_amount", "amount >= 0");
                    table.CheckConstraint("CK_sales_ledger_kind", "kind IN ('sale', 'return', 'void')");
                    table.ForeignKey(
                        name: "FK_sales_ledger_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_billing_versions_effective_month",
                table: "billing_versions",
                column: "effective_month",
                unique: true);
            // The entitlements and the sales ledger are tenant tables: the application role
            // reads them, and only the platform writes them. The commercial terms are a
            // platform table like the price list, protected by the grant.
            migrationBuilder.Sql(
                """
                ALTER TABLE entitlements ENABLE ROW LEVEL SECURITY;
                ALTER TABLE entitlements FORCE ROW LEVEL SECURITY;
                ALTER TABLE sales_ledger ENABLE ROW LEVEL SECURITY;
                ALTER TABLE sales_ledger FORCE ROW LEVEL SECURITY;

                CREATE POLICY entitlements_isolation ON entitlements
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY sales_ledger_isolation ON sales_ledger
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                GRANT SELECT ON entitlements TO bdaey_app;
                GRANT SELECT, INSERT ON sales_ledger TO bdaey_app;

                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;

                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON entitlements TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON billing_versions TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, DELETE ON sales_ledger TO bdaey_platform';
                END
                $$;
                """);

            // The terms the platform starts with: the four numbers and the two grace periods
            // the owner set, from the current month. A later month is a new row, never an edit.
            migrationBuilder.Sql(
                """
                INSERT INTO billing_versions (
                    effective_month, base_monthly_price, commission_rate_percent,
                    extra_branch_monthly_price, facebook_monthly_price, online_grace_days, offline_grace_days)
                VALUES (date_trunc('month', now())::date, 400.00, 2.00, 100.00, 500.00, 10, 20)
                ON CONFLICT (effective_month) DO NOTHING;
                """);

            // The base subscription, the branch allowance and the Facebook module are services
            // the platform sells, so a grant can name one and an invoice line can point at it.
            migrationBuilder.Sql(
                """
                INSERT INTO services (code, name, monthly_price, yearly_price, is_active)
                VALUES ('base', 'Base subscription', NULL, NULL, true),
                       ('branches', 'Offline branches', NULL, NULL, true),
                       ('facebook', 'Facebook page and campaigns', NULL, NULL, true)
                ON CONFLICT (code) DO NOTHING;
                """);

            // Every shop keeps what it has: each enabled tenant_services row becomes an
            // entitlement with no period, so nothing that works today starts expiring, and
            // every shop gets the two offline branches that come with the base subscription.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE t uuid;
                BEGIN
                  FOR t IN SELECT id FROM tenants LOOP
                    PERFORM set_config('app.tenant_id', t::text, true);

                    INSERT INTO entitlements (tenant_id, service_code, quantity, state)
                    SELECT t, service_code, 1, 'granted'
                    FROM tenant_services
                    WHERE tenant_id = t AND enabled AND service_code <> 'branches'
                    ON CONFLICT (tenant_id, service_code) DO NOTHING;

                    INSERT INTO entitlements (tenant_id, service_code, quantity, state)
                    VALUES (t, 'branches', 2, 'granted'), (t, 'base', 1, 'granted')
                    ON CONFLICT (tenant_id, service_code) DO NOTHING;
                  END LOOP;
                END
                $$;
                """);

            // The first commission month is not empty: every order that was delivered or came
            // back is written into the ledger at the goods amount the shop earned.
            migrationBuilder.Sql(
                """
                INSERT INTO sales_ledger (tenant_id, order_id, kind, amount, occurred_at)
                SELECT tenant_id, id, 'sale', greatest(subtotal - discount, 0), updated_at
                FROM orders WHERE status IN ('delivered', 'returned');

                INSERT INTO sales_ledger (tenant_id, order_id, kind, amount, occurred_at)
                SELECT tenant_id, id, 'return', greatest(subtotal - discount, 0), updated_at
                FROM orders WHERE status = 'returned';
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "billing_versions");

            migrationBuilder.DropTable(
                name: "entitlements");

            migrationBuilder.DropTable(
                name: "sales_ledger");

            migrationBuilder.DropColumn(
                name: "billing_version_id",
                table: "invoices");
        }
    }
}



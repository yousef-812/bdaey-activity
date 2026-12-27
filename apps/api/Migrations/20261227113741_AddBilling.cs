using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_tenants_status",
                table: "tenants");

            migrationBuilder.CreateTable(
                name: "expenses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    incurred_on = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_expenses", x => x.id);
                    table.CheckConstraint("CK_expenses_amount", "amount > 0");
                });

            migrationBuilder.CreateTable(
                name: "feedback",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    subject_tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rating = table.Column<int>(type: "integer", nullable: true),
                    body = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feedback", x => x.id);
                    table.CheckConstraint("CK_feedback_rating", "rating IS NULL OR (rating BETWEEN 1 AND 5)");
                    table.ForeignKey(
                        name: "FK_feedback_tenants_subject_tenant_id",
                        column: x => x.subject_tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "invoices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    subject_tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lines = table.Column<string>(type: "jsonb", nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    due_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    issued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    reminded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    paid_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoices", x => x.id);
                    table.CheckConstraint("CK_invoices_status", "status IN ('open', 'paid', 'void')");
                    table.CheckConstraint("CK_invoices_total", "total >= 0");
                    table.ForeignKey(
                        name: "FK_invoices_tenants_subject_tenant_id",
                        column: x => x.subject_tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "services",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    monthly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    yearly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_services", x => x.code);
                    table.CheckConstraint("CK_services_code", "code <> ''");
                    table.CheckConstraint("CK_services_prices", "monthly_price >= 0 AND yearly_price >= 0");
                });

            migrationBuilder.CreateTable(
                name: "tenant_services",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    quota = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenant_services", x => new { x.tenant_id, x.service_code });
                    table.CheckConstraint("CK_tenant_services_code", "service_code <> ''");
                    table.ForeignKey(
                        name: "FK_tenant_services_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tickets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    subject_tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    opened_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tickets", x => x.id);
                    table.CheckConstraint("CK_tickets_status", "status IN ('open', 'pending', 'closed')");
                    table.ForeignKey(
                        name: "FK_tickets_tenants_subject_tenant_id",
                        column: x => x.subject_tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "usage_records",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    metric = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    quantity = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usage_records", x => new { x.tenant_id, x.day, x.metric });
                    table.CheckConstraint("CK_usage_records_quantity", "quantity >= 0");
                    table.ForeignKey(
                        name: "FK_usage_records_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    confirmed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments", x => x.id);
                    table.CheckConstraint("CK_payments_amount", "amount > 0");
                    table.CheckConstraint("CK_payments_method", "method IN ('cash', 'bank_transfer', 'wallet')");
                    table.ForeignKey(
                        name: "FK_payments_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    subject_tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    cycle = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    period_start = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    period_end = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subscriptions", x => x.id);
                    table.CheckConstraint("CK_subscriptions_cycle", "cycle IN ('monthly', 'yearly')");
                    table.CheckConstraint("CK_subscriptions_period", "period_end > period_start");
                    table.CheckConstraint("CK_subscriptions_status", "status IN ('active', 'past_due', 'cancelled')");
                    table.ForeignKey(
                        name: "FK_subscriptions_services_service_code",
                        column: x => x.service_code,
                        principalTable: "services",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_subscriptions_tenants_subject_tenant_id",
                        column: x => x.subject_tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ticket_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: true),
                    body = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ticket_messages", x => x.id);
                    table.CheckConstraint("CK_ticket_messages_author", "author_kind IN ('tenant', 'platform')");
                    table.ForeignKey(
                        name: "FK_ticket_messages_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_tenants_status",
                table: "tenants",
                sql: "status IN ('active', 'read_only', 'suspended', 'closed')");

            migrationBuilder.CreateIndex(
                name: "IX_feedback_subject_tenant_id",
                table: "feedback",
                column: "subject_tenant_id");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_number",
                table: "invoices",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_invoices_subject_tenant_id",
                table: "invoices",
                column: "subject_tenant_id");

            migrationBuilder.CreateIndex(
                name: "IX_payments_invoice_id",
                table: "payments",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "IX_payments_method_reference",
                table: "payments",
                columns: new[] { "method", "reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_service_code",
                table: "subscriptions",
                column: "service_code");

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_subject_tenant_id_service_code",
                table: "subscriptions",
                columns: new[] { "subject_tenant_id", "service_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ticket_messages_ticket_id",
                table: "ticket_messages",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "IX_tickets_subject_tenant_id",
                table: "tickets",
                column: "subject_tenant_id");

            // The tenant status constraint itself was regenerated by the model diff: the billing
            // job puts a shop into read_only when an invoice is past its grace, and closed is
            // what a tenant asks for.
            // Which services a shop may use, and what it used. Both are tenant tables under
            // row level security. The application role may read its own service grants and
            // nothing more, so only the platform can grant a service; it records its own usage.
            migrationBuilder.Sql(
                """
                ALTER TABLE tenant_services ENABLE ROW LEVEL SECURITY;
                ALTER TABLE tenant_services FORCE ROW LEVEL SECURITY;
                ALTER TABLE usage_records ENABLE ROW LEVEL SECURITY;
                ALTER TABLE usage_records FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_services_isolation ON tenant_services
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY usage_records_isolation ON usage_records
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                GRANT SELECT ON tenant_services TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON usage_records TO bdaey_app;
                """);

            // The billing and operations tables belong to the platform: no row level security,
            // because there is no tenant to scope them to, and the grant is what protects them.
            // The application role gets nothing on any of them.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;

                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON services TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON subscriptions TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON invoices TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON payments TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON expenses TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON tickets TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ticket_messages TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON feedback TO bdaey_platform';

                  -- The platform is the only writer of a tenant's service grants, and it reads
                  -- the usage the tenant recorded.
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON tenant_services TO bdaey_platform';
                  EXECUTE 'GRANT SELECT ON usage_records TO bdaey_platform';
                END
                $$;
                """);

            // The invoice number is what a tenant quotes when it pays, so it comes from a
            // sequence rather than from a count of rows: two invoices issued at once never
            // share one, and a deleted invoice never reuses a number.
            migrationBuilder.Sql(
                """
                CREATE SEQUENCE IF NOT EXISTS invoice_number_seq START WITH 1000;

                DO $$
                BEGIN
                  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    EXECUTE 'GRANT USAGE ON SEQUENCE invoice_number_seq TO bdaey_platform';
                  END IF;
                END
                $$;
                """);


            // The three modules this build sells, with no price: a price is the owner's own
            // number and nothing here invents one. They exist so that a grant can name them.
            migrationBuilder.Sql(
                """
                INSERT INTO services (code, name, monthly_price, yearly_price, is_active)
                VALUES ('catalog', 'Catalog', NULL, NULL, true),
                       ('inventory', 'Inventory', NULL, NULL, true),
                       ('storefront', 'Storefront', NULL, NULL, true)
                ON CONFLICT (code) DO NOTHING;

                -- Every shop that already exists keeps working: the schema change grants it what
                -- it has been using, and the platform withdraws anything it should not have.
                -- tenant_services is already under FORCE row level security here, so each
                -- tenant's grant is written with that tenant's own context set.
                DO $$
                DECLARE t uuid;
                BEGIN
                  FOR t IN SELECT id FROM tenants LOOP
                    PERFORM set_config('app.tenant_id', t::text, true);
                    INSERT INTO tenant_services (tenant_id, service_code, enabled, quota)
                    SELECT t, code, true, '{}'::jsonb FROM services
                    ON CONFLICT (tenant_id, service_code) DO NOTHING;
                  END LOOP;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SEQUENCE IF EXISTS invoice_number_seq;");

            migrationBuilder.DropTable(
                name: "expenses");

            migrationBuilder.DropTable(
                name: "feedback");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "subscriptions");

            migrationBuilder.DropTable(
                name: "tenant_services");

            migrationBuilder.DropTable(
                name: "ticket_messages");

            migrationBuilder.DropTable(
                name: "usage_records");

            migrationBuilder.DropTable(
                name: "invoices");

            migrationBuilder.DropTable(
                name: "services");

            migrationBuilder.DropTable(
                name: "tickets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_tenants_status",
                table: "tenants");

            migrationBuilder.AddCheckConstraint(
                name: "CK_tenants_status",
                table: "tenants",
                sql: "status IN ('active', 'suspended')");
        }
    }
}

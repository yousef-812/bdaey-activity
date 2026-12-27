using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "branches",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    is_online = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    safety_reserve = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_branches", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_branches_safety_reserve", "safety_reserve >= 0");
                    table.ForeignKey(
                        name: "FK_branches_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "receipts",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_receipts", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_receipts_branches_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reservations",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    ref_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ref_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservations", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_reservations_quantity", "quantity > 0");
                    table.CheckConstraint("CK_reservations_status", "status IN ('held', 'consumed', 'released')");
                    table.ForeignKey(
                        name: "FK_reservations_branches_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_reservations_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    on_hand = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    reserved = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock", x => new { x.tenant_id, x.branch_id, x.variant_id });
                    table.CheckConstraint("CK_stock_reserved", "reserved >= 0");
                    table.ForeignKey(
                        name: "FK_stock_branches_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_stock_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_counts",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    applied_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_counts", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_stock_counts_status", "status IN ('open', 'applied', 'cancelled')");
                    table.ForeignKey(
                        name: "FK_stock_counts_branches_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delta = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ref_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ref_id = table.Column<Guid>(type: "uuid", nullable: true),
                    unit_cost = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_movements", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_stock_movements_delta", "delta <> 0");
                    table.CheckConstraint("CK_stock_movements_kind", "kind IN ('receive', 'sale', 'return', 'transfer_out', 'transfer_in', 'count', 'adjust')");
                    table.CheckConstraint("CK_stock_movements_unit_cost", "unit_cost is null or unit_cost >= 0");
                    table.ForeignKey(
                        name: "FK_stock_movements_branches_tenant_id_branch_id",
                        columns: x => new { x.tenant_id, x.branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_stock_movements_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "transfers",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    from_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfers", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_transfers_branches", "from_branch_id <> to_branch_id");
                    table.CheckConstraint("CK_transfers_status", "status IN ('draft', 'sent', 'received', 'cancelled')");
                    table.ForeignKey(
                        name: "FK_transfers_branches_tenant_id_from_branch_id",
                        columns: x => new { x.tenant_id, x.from_branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_transfers_branches_tenant_id_to_branch_id",
                        columns: x => new { x.tenant_id, x.to_branch_id },
                        principalTable: "branches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "receipt_lines",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(12,2)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_receipt_lines", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_receipt_lines_quantity", "quantity > 0");
                    table.CheckConstraint("CK_receipt_lines_unit_cost", "unit_cost is null or unit_cost >= 0");
                    table.ForeignKey(
                        name: "FK_receipt_lines_receipts_tenant_id_receipt_id",
                        columns: x => new { x.tenant_id, x.receipt_id },
                        principalTable: "receipts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_receipt_lines_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_count_lines",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    count_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    counted = table.Column<int>(type: "integer", nullable: false),
                    on_hand_at_scan = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_count_lines", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_stock_count_lines_counted", "counted >= 0");
                    table.ForeignKey(
                        name: "FK_stock_count_lines_stock_counts_tenant_id_count_id",
                        columns: x => new { x.tenant_id, x.count_id },
                        principalTable: "stock_counts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_stock_count_lines_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "transfer_lines",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfer_lines", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_transfer_lines_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "FK_transfer_lines_transfers_tenant_id_transfer_id",
                        columns: x => new { x.tenant_id, x.transfer_id },
                        principalTable: "transfers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_transfer_lines_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_branches_tenant_id_name",
                table: "branches",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_branches_tenant_id_online",
                table: "branches",
                column: "tenant_id",
                unique: true,
                filter: "is_online");

            migrationBuilder.CreateIndex(
                name: "IX_receipt_lines_tenant_id_receipt_id",
                table: "receipt_lines",
                columns: new[] { "tenant_id", "receipt_id" });

            migrationBuilder.CreateIndex(
                name: "IX_receipt_lines_tenant_id_variant_id",
                table: "receipt_lines",
                columns: new[] { "tenant_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_receipts_tenant_id_branch_id",
                table: "receipts",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_reservations_tenant_id_branch_id",
                table: "reservations",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_tenant_id_status",
                table: "reservations",
                columns: new[] { "tenant_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_reservations_tenant_id_variant_id",
                table: "reservations",
                columns: new[] { "tenant_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_tenant_id_variant_id",
                table: "stock",
                columns: new[] { "tenant_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_stock_count_lines_tenant_id_variant_id",
                table: "stock_count_lines",
                columns: new[] { "tenant_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "ux_stock_count_lines_tenant_id_count_id_variant_id",
                table: "stock_count_lines",
                columns: new[] { "tenant_id", "count_id", "variant_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_stock_counts_tenant_id_branch_id",
                table: "stock_counts",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_id_branch_id_variant_id",
                table: "stock_movements",
                columns: new[] { "tenant_id", "branch_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_id_created_at",
                table: "stock_movements",
                columns: new[] { "tenant_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_stock_movements_tenant_id_variant_id",
                table: "stock_movements",
                columns: new[] { "tenant_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_transfer_lines_tenant_id_transfer_id",
                table: "transfer_lines",
                columns: new[] { "tenant_id", "transfer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_transfer_lines_tenant_id_variant_id",
                table: "transfer_lines",
                columns: new[] { "tenant_id", "variant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_transfers_tenant_id_from_branch_id",
                table: "transfers",
                columns: new[] { "tenant_id", "from_branch_id" });

            migrationBuilder.CreateIndex(
                name: "IX_transfers_tenant_id_to_branch_id",
                table: "transfers",
                columns: new[] { "tenant_id", "to_branch_id" });
            // Every shop starts with one branch. Existing tenants get theirs here, before
            // row level security goes on; the platform creates one for each new tenant.
            migrationBuilder.Sql(
                """
                INSERT INTO branches (tenant_id, name, is_active, is_online, safety_reserve)
                SELECT id, 'Main', true, true, 1 FROM tenants
                ON CONFLICT DO NOTHING;
                """);

            // Row level security, one FOR ALL policy per table, and the application's grants.
            // `stock` is written only by InventoryService, which also writes the movement in
            // the same transaction; `stock_movements` is append only - SELECT and INSERT and
            // nothing else - so the ledger cannot be edited to match a wrong balance.
            migrationBuilder.Sql(
                """
                ALTER TABLE branches ENABLE ROW LEVEL SECURITY;
                ALTER TABLE branches FORCE ROW LEVEL SECURITY;

                ALTER TABLE stock ENABLE ROW LEVEL SECURITY;
                ALTER TABLE stock FORCE ROW LEVEL SECURITY;

                ALTER TABLE stock_movements ENABLE ROW LEVEL SECURITY;
                ALTER TABLE stock_movements FORCE ROW LEVEL SECURITY;

                ALTER TABLE reservations ENABLE ROW LEVEL SECURITY;
                ALTER TABLE reservations FORCE ROW LEVEL SECURITY;

                ALTER TABLE receipts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE receipts FORCE ROW LEVEL SECURITY;

                ALTER TABLE receipt_lines ENABLE ROW LEVEL SECURITY;
                ALTER TABLE receipt_lines FORCE ROW LEVEL SECURITY;

                ALTER TABLE transfers ENABLE ROW LEVEL SECURITY;
                ALTER TABLE transfers FORCE ROW LEVEL SECURITY;

                ALTER TABLE transfer_lines ENABLE ROW LEVEL SECURITY;
                ALTER TABLE transfer_lines FORCE ROW LEVEL SECURITY;

                ALTER TABLE stock_counts ENABLE ROW LEVEL SECURITY;
                ALTER TABLE stock_counts FORCE ROW LEVEL SECURITY;

                ALTER TABLE stock_count_lines ENABLE ROW LEVEL SECURITY;
                ALTER TABLE stock_count_lines FORCE ROW LEVEL SECURITY;

                CREATE POLICY branches_isolation ON branches
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY stock_isolation ON stock
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY stock_movements_isolation ON stock_movements
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY reservations_isolation ON reservations
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY receipts_isolation ON receipts
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY receipt_lines_isolation ON receipt_lines
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY transfers_isolation ON transfers
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY transfer_lines_isolation ON transfer_lines
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY stock_counts_isolation ON stock_counts
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY stock_count_lines_isolation ON stock_count_lines
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                GRANT SELECT, INSERT, UPDATE ON branches TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON stock TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON reservations TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON transfers TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON stock_counts TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON stock_count_lines TO bdaey_app;

                GRANT SELECT, INSERT ON stock_movements TO bdaey_app;
                GRANT SELECT, INSERT ON receipts TO bdaey_app;
                GRANT SELECT, INSERT ON receipt_lines TO bdaey_app;
                GRANT SELECT, INSERT ON transfer_lines TO bdaey_app;

                GRANT USAGE ON SEQUENCE stock_movements_id_seq TO bdaey_app;

                -- The platform creates a tenant's first branch, and nothing else here.
                GRANT SELECT, INSERT ON branches TO bdaey_platform;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "receipt_lines");

            migrationBuilder.DropTable(
                name: "reservations");

            migrationBuilder.DropTable(
                name: "stock");

            migrationBuilder.DropTable(
                name: "stock_count_lines");

            migrationBuilder.DropTable(
                name: "stock_movements");

            migrationBuilder.DropTable(
                name: "transfer_lines");

            migrationBuilder.DropTable(
                name: "receipts");

            migrationBuilder.DropTable(
                name: "stock_counts");

            migrationBuilder.DropTable(
                name: "transfers");

            migrationBuilder.DropTable(
                name: "branches");
        }
    }
}

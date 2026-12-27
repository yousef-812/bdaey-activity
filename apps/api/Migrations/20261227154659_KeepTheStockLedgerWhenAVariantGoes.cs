using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class KeepTheStockLedgerWhenAVariantGoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_receipt_lines_variants_tenant_id_variant_id",
                table: "receipt_lines");

            migrationBuilder.DropForeignKey(
                name: "FK_reservations_variants_tenant_id_variant_id",
                table: "reservations");

            migrationBuilder.DropForeignKey(
                name: "FK_stock_variants_tenant_id_variant_id",
                table: "stock");

            migrationBuilder.DropForeignKey(
                name: "FK_stock_count_lines_variants_tenant_id_variant_id",
                table: "stock_count_lines");

            migrationBuilder.DropForeignKey(
                name: "FK_stock_movements_variants_tenant_id_variant_id",
                table: "stock_movements");

            migrationBuilder.DropForeignKey(
                name: "FK_transfer_lines_variants_tenant_id_variant_id",
                table: "transfer_lines");

            migrationBuilder.AddForeignKey(
                name: "FK_receipt_lines_variants_tenant_id_variant_id",
                table: "receipt_lines",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "FK_reservations_variants_tenant_id_variant_id",
                table: "reservations",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "FK_stock_variants_tenant_id_variant_id",
                table: "stock",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "FK_stock_count_lines_variants_tenant_id_variant_id",
                table: "stock_count_lines",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "FK_stock_movements_variants_tenant_id_variant_id",
                table: "stock_movements",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "FK_transfer_lines_variants_tenant_id_variant_id",
                table: "transfer_lines",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_receipt_lines_variants_tenant_id_variant_id",
                table: "receipt_lines");

            migrationBuilder.DropForeignKey(
                name: "FK_reservations_variants_tenant_id_variant_id",
                table: "reservations");

            migrationBuilder.DropForeignKey(
                name: "FK_stock_variants_tenant_id_variant_id",
                table: "stock");

            migrationBuilder.DropForeignKey(
                name: "FK_stock_count_lines_variants_tenant_id_variant_id",
                table: "stock_count_lines");

            migrationBuilder.DropForeignKey(
                name: "FK_stock_movements_variants_tenant_id_variant_id",
                table: "stock_movements");

            migrationBuilder.DropForeignKey(
                name: "FK_transfer_lines_variants_tenant_id_variant_id",
                table: "transfer_lines");

            migrationBuilder.AddForeignKey(
                name: "FK_receipt_lines_variants_tenant_id_variant_id",
                table: "receipt_lines",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_reservations_variants_tenant_id_variant_id",
                table: "reservations",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_stock_variants_tenant_id_variant_id",
                table: "stock",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_stock_count_lines_variants_tenant_id_variant_id",
                table: "stock_count_lines",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_stock_movements_variants_tenant_id_variant_id",
                table: "stock_movements",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_transfer_lines_variants_tenant_id_variant_id",
                table: "transfer_lines",
                columns: new[] { "tenant_id", "variant_id" },
                principalTable: "variants",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Cascade);
        }
    }
}

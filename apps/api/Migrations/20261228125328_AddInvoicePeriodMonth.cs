using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoicePeriodMonth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invoices_subject_tenant_id",
                table: "invoices");

            migrationBuilder.AddColumn<DateOnly>(
                name: "period_month",
                table: "invoices",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_invoices_subject_tenant_id_period_month",
                table: "invoices",
                columns: new[] { "subject_tenant_id", "period_month" },
                unique: true,
                filter: "period_month IS NOT NULL");

            // The ledger is append only in intent, so the platform role must not be able to
            // delete a row either: it keeps SELECT and INSERT, like the application role.
            migrationBuilder.Sql("""
                REVOKE DELETE ON sales_ledger FROM bdaey_platform;
                """);

            // The first backfill took both timestamps from the order, so a returned order
            // landed its sale in the month it came back in. The events already carry the
            // real times: the sale belongs to the delivered event, the return to the returned
            // one. This corrects the rows that backfill wrote and is a no-op afterwards.
            migrationBuilder.Sql("""
                UPDATE sales_ledger l
                SET occurred_at = e.created_at
                FROM order_events e
                WHERE e.tenant_id = l.tenant_id AND e.order_id = l.order_id
                  AND e.kind = 'delivered' AND l.kind = 'sale';

                UPDATE sales_ledger l
                SET occurred_at = e.created_at
                FROM order_events e
                WHERE e.tenant_id = l.tenant_id AND e.order_id = l.order_id
                  AND e.kind = 'returned' AND l.kind = 'return';
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invoices_subject_tenant_id_period_month",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "period_month",
                table: "invoices");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_subject_tenant_id",
                table: "invoices",
                column: "subject_tenant_id");
        }
    }
}

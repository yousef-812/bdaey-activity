using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPriceVersionsAndNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "service_prices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    service_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    monthly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    yearly_price = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    effective_month = table.Column<DateOnly>(type: "date", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_prices", x => x.id);
                    table.CheckConstraint("CK_service_prices_month", "date_part('day', effective_month) = 1");
                    table.CheckConstraint("CK_service_prices_price", "coalesce(monthly_price, 0) >= 0 and coalesce(yearly_price, 0) >= 0");
                    table.ForeignKey(
                        name: "FK_service_prices_services_service_code",
                        column: x => x.service_code,
                        principalTable: "services",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    subject_tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    service_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    price_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    effective_month = table.Column<DateOnly>(type: "date", nullable: true),
                    body = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    read_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.CheckConstraint("CK_notifications_channel", "channel in ('in_app')");
                    table.CheckConstraint("CK_notifications_kind", "kind in ('price_change_announced', 'price_change_reminder')");
                    table.ForeignKey(
                        name: "FK_notifications_service_prices_price_version_id",
                        column: x => x.price_version_id,
                        principalTable: "service_prices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_notifications_tenants_subject_tenant_id",
                        column: x => x.subject_tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_price_version_id",
                table: "notifications",
                column: "price_version_id");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_subject_tenant_id_kind_price_version_id",
                table: "notifications",
                columns: new[] { "subject_tenant_id", "kind", "price_version_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_prices_service_code_effective_month",
                table: "service_prices",
                columns: new[] { "service_code", "effective_month" },
                unique: true);

            // Both tables belong to the platform, which is the only writer: a price is the
            // owner's own number, and a notice is written for every active shop at once, in
            // one statement that no per-tenant policy can scope. Row level security therefore
            // cannot carry notifications, so the grant is what protects it: the application
            // role may read a notice and may change nothing but read_at, and the account
            // endpoint still filters on the shop in the session.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;

                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON service_prices TO bdaey_platform';
                  EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON notifications TO bdaey_platform';
                END
                $$;

                GRANT SELECT ON notifications TO bdaey_app;
                GRANT UPDATE (read_at) ON notifications TO bdaey_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "service_prices");
        }
    }
}

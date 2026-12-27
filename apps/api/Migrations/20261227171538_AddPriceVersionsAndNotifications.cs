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
            migrationBuilder.DropCheckConstraint(
                name: "CK_services_prices",
                table: "services");

            migrationBuilder.DropColumn(
                name: "monthly_price",
                table: "services");

            migrationBuilder.DropColumn(
                name: "yearly_price",
                table: "services");

            // The price book and the notices are the platform's, like the rest of billing:
            // the application role has no grant on either, and a shop reads its own notices
            // through the account endpoints on the platform connection.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON service_prices TO bdaey_platform';
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON notifications TO bdaey_platform';
                  ELSE
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "monthly_price",
                table: "services",
                type: "numeric(12,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "yearly_price",
                table: "services",
                type: "numeric(12,2)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_services_prices",
                table: "services",
                sql: "monthly_price >= 0 AND yearly_price >= 0");
        }
    }
}

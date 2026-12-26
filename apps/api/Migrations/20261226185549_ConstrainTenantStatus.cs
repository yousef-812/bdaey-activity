using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class ConstrainTenantStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_tenants_status",
                table: "tenants",
                sql: "status IN ('active', 'suspended')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_tenants_status",
                table: "tenants");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <summary>
    /// The app role's right to delete a delivery zone.
    ///
    /// <c>shipping_zones</c> was granted SELECT, INSERT and UPDATE when it was created, and no
    /// DELETE, because at the time a zone could only be switched off. A zone the shop no longer
    /// delivers to at all now has to go, and without this the delete is a 42501 from PostgreSQL
    /// that reaches the browser as a 500. The grant is stated here rather than in the migration
    /// that created the table because that migration has already run everywhere.
    /// </summary>
    public partial class ZoneDeletePrivilege : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("GRANT DELETE ON shipping_zones TO bdaey_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE DELETE ON shipping_zones FROM bdaey_app;");
        }
    }
}

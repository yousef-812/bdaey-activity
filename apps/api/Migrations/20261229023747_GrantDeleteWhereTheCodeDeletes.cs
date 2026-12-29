using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <summary>
    /// The DELETE the application role needs wherever the code deletes, stated again.
    ///
    /// A shop's home sections are replaced, not edited: the write deletes the shop's sections
    /// and inserts the new ones. The grant lived in the migration that created the table, so a
    /// database migrated before that line existed has SELECT, INSERT and UPDATE and no DELETE,
    /// and setting up a shop's home page answers 500 with "permission denied for table
    /// home_sections". A database created from scratch has the grant and hides it, which is
    /// why the tests were green: the same shape as the platform role that could not read its
    /// own table, and the second time a missing grant has looked like a broken screen.
    ///
    /// blocked_phones has the same gap for the same reason: unblocking a phone deletes the row.
    ///
    /// The privileges are asserted in AppRoleDeleteTests, table by table, so the next table the
    /// code deletes from has to be granted on purpose.
    /// </summary>
    public partial class GrantDeleteWhereTheCodeDeletes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- The role exists before the migrations run; 01-roles.sh creates it.
                GRANT DELETE ON home_sections TO bdaey_app;
                GRANT DELETE ON blocked_phones TO bdaey_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to exactly the state this migration found: the two tables the code deletes
            // from and the application role cannot.
            migrationBuilder.Sql(
                """
                REVOKE DELETE ON home_sections FROM bdaey_app;
                REVOKE DELETE ON blocked_phones FROM bdaey_app;
                """);
        }
    }
}

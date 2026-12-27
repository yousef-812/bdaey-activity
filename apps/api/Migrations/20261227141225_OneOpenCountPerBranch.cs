using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class OneOpenCountPerBranch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {


            // One open count per branch: two open counts would let the same correction be
            // applied twice, and a count is a statement about what is on the shelf, so a
            // branch can only be counting one of them at a time. Applying or cancelling the
            // count frees the branch for the next one.
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX IF NOT EXISTS ux_stock_counts_one_open_per_branch
                  ON stock_counts (tenant_id, branch_id)
                  WHERE status = 'open';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_stock_counts_one_open_per_branch;");

        }
    }
}

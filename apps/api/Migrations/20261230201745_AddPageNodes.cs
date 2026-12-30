using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPageNodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "page_nodes",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    page = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_page_nodes", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_page_nodes_kind", "kind in ('container', 'component')");
                    table.CheckConstraint("CK_page_nodes_page", "page in ('home', 'product', 'listing', 'cart')");
                    table.CheckConstraint("CK_page_nodes_sort", "sort >= 0");
                    table.ForeignKey(
                        name: "FK_page_nodes_page_nodes_tenant_id_parent_id",
                        columns: x => new { x.tenant_id, x.parent_id },
                        principalTable: "page_nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_page_nodes_tenant_id_page_parent_id_sort",
                table: "page_nodes",
                columns: new[] { "tenant_id", "page", "parent_id", "sort" });

            migrationBuilder.CreateIndex(
                name: "IX_page_nodes_tenant_id_parent_id",
                table: "page_nodes",
                columns: new[] { "tenant_id", "parent_id" });
        // Row level security, the same boundary as every other tenant table: the policy is the
        // isolation, and the app user is never the owner.
        migrationBuilder.Sql(
            """
            ALTER TABLE page_nodes ENABLE ROW LEVEL SECURITY;
            ALTER TABLE page_nodes FORCE ROW LEVEL SECURITY;

            CREATE POLICY page_nodes_isolation ON page_nodes
                USING (tenant_id = (NULLIF(current_setting('app.tenant_id'::text, true), ''::text))::uuid)
                WITH CHECK (tenant_id = (NULLIF(current_setting('app.tenant_id'::text, true), ''::text))::uuid);

            GRANT SELECT, INSERT, UPDATE, DELETE ON page_nodes TO bdaey_app;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "page_nodes");
        }
    }
}

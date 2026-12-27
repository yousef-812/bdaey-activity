using System;
using System.Net;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPasswordResetAndSessionDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "id",
                table: "sessions",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.AddColumn<IPAddress>(
                name: "ip",
                table: "sessions",
                type: "inet",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "user_agent",
                table: "sessions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "password_reset_tokens",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_by_platform = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_password_reset_tokens", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_password_reset_tokens_expires_after_created", "expires_at > created_at");
                    table.CheckConstraint("CK_password_reset_tokens_token_hash_length", "octet_length(token_hash) = 32");
                    table.ForeignKey(
                        name: "FK_password_reset_tokens_users_tenant_id_user_id",
                        columns: x => new { x.tenant_id, x.user_id },
                        principalTable: "users",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_sessions_tenant_id_id",
                table: "sessions",
                columns: new[] { "tenant_id", "id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_password_reset_tokens_tenant_id_user_id",
                table: "password_reset_tokens",
                columns: new[] { "tenant_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ux_password_reset_tokens_tenant_id_token_hash",
                table: "password_reset_tokens",
                columns: new[] { "tenant_id", "token_hash" },
                unique: true);

            // Row level security, the isolation policy and the grants, the same shape as
            // users and sessions. The app may create a token, read it and set used_at:
            // no UPDATE on anything else, so a token cannot be rewritten into a longer
            // life or moved to another user, and no DELETE, so consuming one is a stamp
            // rather than a removal. The platform may only insert, which is how an
            // administrator produces a reset link for a tenant user.
            migrationBuilder.Sql(
                """
                ALTER TABLE password_reset_tokens ENABLE ROW LEVEL SECURITY;
                ALTER TABLE password_reset_tokens FORCE ROW LEVEL SECURITY;

                CREATE POLICY password_reset_tokens_isolation ON password_reset_tokens
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                GRANT SELECT, INSERT ON password_reset_tokens TO bdaey_app;
                GRANT UPDATE (used_at) ON password_reset_tokens TO bdaey_app;

                DO $$
                BEGIN
                  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    -- Issuing a link also voids the older ones, and that is an UPDATE
                    -- whose WHERE clause has to read the rows first: without SELECT the
                    -- stamp cannot find anything to stamp. The write stays on used_at
                    -- alone, so the platform still cannot rewrite a hash, an owner or an
                    -- expiry, and it still cannot delete a row. Two statements on
                    -- purpose: a column list in a GRANT applies to every privilege in it,
                    -- so "GRANT INSERT, UPDATE (used_at)" would grant INSERT on used_at
                    -- alone and no row could be inserted.
                    EXECUTE 'GRANT SELECT, INSERT ON password_reset_tokens TO bdaey_platform';
                    EXECUTE 'GRANT UPDATE (used_at) ON password_reset_tokens TO bdaey_platform';
                  END IF;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP POLICY IF EXISTS password_reset_tokens_isolation ON password_reset_tokens;");

            migrationBuilder.DropTable(
                name: "password_reset_tokens");

            migrationBuilder.DropIndex(
                name: "ux_sessions_tenant_id_id",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "id",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "ip",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "user_agent",
                table: "sessions");
        }
    }
}

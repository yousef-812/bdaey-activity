using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class OneUnusedResetTokenPerUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A database that already has two live tokens for one user would fail the unique
            // index below, so the older ones are spent first and the newest is kept. The table
            // is under FORCE row level security, which applies to the owner running this
            // migration too, so the work is done one tenant at a time with that tenant's
            // context set - the same way the billing migration backfills tenant_services.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE t uuid;
                BEGIN
                  FOR t IN SELECT id FROM tenants LOOP
                    PERFORM set_config('app.tenant_id', t::text, true);
                    UPDATE password_reset_tokens p
                    SET used_at = now()
                    WHERE p.used_at IS NULL
                      AND p.id <> (
                        SELECT q.id FROM password_reset_tokens q
                        WHERE q.tenant_id = p.tenant_id
                          AND q.user_id = p.user_id
                          AND q.used_at IS NULL
                        ORDER BY q.created_at DESC, q.id DESC
                        LIMIT 1);
                  END LOOP;
                END
                $$;
                """);
            migrationBuilder.DropIndex(
                name: "ix_password_reset_tokens_tenant_id_user_id",
                table: "password_reset_tokens");

            migrationBuilder.CreateIndex(
                name: "ix_password_reset_tokens_tenant_id_user_id",
                table: "password_reset_tokens",
                columns: new[] { "tenant_id", "user_id" },
                unique: true,
                filter: "used_at is null");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A database that already has two live tokens for one user would fail the unique
            // index below, so the older ones are spent first and the newest is kept. The table
            // is under FORCE row level security, which applies to the owner running this
            // migration too, so the work is done one tenant at a time with that tenant's
            // context set - the same way the billing migration backfills tenant_services.
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE t uuid;
                BEGIN
                  FOR t IN SELECT id FROM tenants LOOP
                    PERFORM set_config('app.tenant_id', t::text, true);
                    UPDATE password_reset_tokens p
                    SET used_at = now()
                    WHERE p.used_at IS NULL
                      AND p.id <> (
                        SELECT q.id FROM password_reset_tokens q
                        WHERE q.tenant_id = p.tenant_id
                          AND q.user_id = p.user_id
                          AND q.used_at IS NULL
                        ORDER BY q.created_at DESC, q.id DESC
                        LIMIT 1);
                  END LOOP;
                END
                $$;
                """);
            migrationBuilder.DropIndex(
                name: "ix_password_reset_tokens_tenant_id_user_id",
                table: "password_reset_tokens");

            migrationBuilder.CreateIndex(
                name: "ix_password_reset_tokens_tenant_id_user_id",
                table: "password_reset_tokens",
                columns: new[] { "tenant_id", "user_id" });
        }
    }
}

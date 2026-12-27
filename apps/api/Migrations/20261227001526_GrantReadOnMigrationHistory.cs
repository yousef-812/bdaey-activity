using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <summary>
    /// The readiness probe reports which migration the schema is at, and it runs as the
    /// application's role. That role has no grant on the migrations history table, which
    /// belongs to the schema owner, so the probe would answer 503 on a perfectly healthy
    /// database. Read-only, and only that table.
    /// </summary>
    public partial class GrantReadOnMigrationHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                GRANT SELECT ON "__EFMigrationsHistory" TO bdaey_app;

                DO $$
                BEGIN
                  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    EXECUTE 'GRANT SELECT ON "__EFMigrationsHistory" TO bdaey_platform';
                  END IF;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE SELECT ON "__EFMigrationsHistory" FROM bdaey_app;

                DO $$
                BEGIN
                  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    EXECUTE 'REVOKE SELECT ON "__EFMigrationsHistory" FROM bdaey_platform';
                  END IF;
                END
                $$;
                """);
        }
    }
}

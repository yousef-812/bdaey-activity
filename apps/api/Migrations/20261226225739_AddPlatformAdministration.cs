using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "platform_admins",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    totp_secret = table.Column<byte[]>(type: "bytea", nullable: true),
                    totp_confirmed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_totp_step = table.Column<long>(type: "bigint", nullable: true),
                    failed_login_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    locked_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_platform_admins", x => x.id);
                    table.CheckConstraint("CK_platform_admins_email_lowercase", "email = lower(btrim(email))");
                });

            migrationBuilder.CreateTable(
                name: "platform_audit_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    admin_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    subject_tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    details = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_platform_audit_logs", x => x.id);
                    table.CheckConstraint("CK_platform_audit_logs_action", "action <> ''");
                });

            migrationBuilder.CreateTable(
                name: "platform_recovery_codes",
                columns: table => new
                {
                    admin_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    used_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_platform_recovery_codes", x => new { x.admin_id, x.code_hash });
                    table.ForeignKey(
                        name: "FK_platform_recovery_codes_platform_admins_admin_id",
                        column: x => x.admin_id,
                        principalTable: "platform_admins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "platform_sessions",
                columns: table => new
                {
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    admin_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mfa_passed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_platform_sessions", x => x.token_hash);
                    table.CheckConstraint("CK_platform_sessions_expires_after_created", "expires_at > created_at");
                    table.ForeignKey(
                        name: "FK_platform_sessions_platform_admins_admin_id",
                        column: x => x.admin_id,
                        principalTable: "platform_admins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_platform_admins_email",
                table: "platform_admins",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_platform_audit_logs_created_at",
                table: "platform_audit_logs",
                column: "created_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_platform_sessions_admin_id",
                table: "platform_sessions",
                column: "admin_id");

            // The platform role's grants. They are the whole isolation story for these
            // tables: the platform tables belong to no tenant, carry no tenant id and
            // have no row level security, so what keeps bdaey_app out of them is that it
            // was never granted anything on them, and what keeps the platform role out of
            // the rest is that it is granted only this.
            //
            // The grants are not optional, so this fails rather than skipping them. A
            // migration that quietly recorded itself while granting nothing would leave the
            // platform role unusable for good: the migration is marked applied, and running
            // it again does nothing. A deployment with no platform role creates it first
            // (docker/postgres/init/01-roles.sh does) and then migrates.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;

                  BEGIN
                    -- Its own tables: it runs them.
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON platform_admins TO bdaey_platform';
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON platform_sessions TO bdaey_platform';
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON platform_recovery_codes TO bdaey_platform';

                    -- The platform trail is append-only for the platform too: it may add a
                    -- row and read it back, never change or remove one.
                    EXECUTE 'GRANT SELECT, INSERT ON platform_audit_logs TO bdaey_platform';

                    -- Provisioning: tenants and domains are not tenant-scoped tables, so
                    -- they need no tenant context. users and audit_logs are, and row
                    -- level security applies to this role exactly as it does to bdaey_app:
                    -- app.tenant_id has to be set inside the transaction first.
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE ON tenants TO bdaey_platform';
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON domains TO bdaey_platform';
                    EXECUTE 'GRANT SELECT, INSERT ON users TO bdaey_platform';
                    EXECUTE 'GRANT SELECT, INSERT ON audit_logs TO bdaey_platform';
                  END;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the tables takes their grants with them; the grants on the shared
            // tables are removed explicitly.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                  END IF;

                  BEGIN
                    EXECUTE 'REVOKE SELECT, INSERT, UPDATE ON tenants FROM bdaey_platform';
                    EXECUTE 'REVOKE SELECT, INSERT, UPDATE, DELETE ON domains FROM bdaey_platform';
                    EXECUTE 'REVOKE SELECT, INSERT ON users FROM bdaey_platform';
                    EXECUTE 'REVOKE SELECT, INSERT ON audit_logs FROM bdaey_platform';
                  END;
                END
                $$;
                """);

            migrationBuilder.DropTable(
                name: "platform_audit_logs");

            migrationBuilder.DropTable(
                name: "platform_recovery_codes");

            migrationBuilder.DropTable(
                name: "platform_sessions");

            migrationBuilder.DropTable(
                name: "platform_admins");
        }
    }
}

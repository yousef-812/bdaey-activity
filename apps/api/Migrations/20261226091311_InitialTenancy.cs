using System;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class InitialTenancy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_tables WHERE schemaname = 'public' AND tablename = 'tenants') THEN
                    CREATE TABLE tenants (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        name VARCHAR(200) NOT NULL,
                        status VARCHAR(50) NOT NULL,
                        created_at TIMESTAMPTZ NOT NULL DEFAULT now()
                    );
                  END IF;
                  IF NOT EXISTS (SELECT 1 FROM pg_tables WHERE schemaname = 'public' AND tablename = 'domains') THEN
                    CREATE TABLE domains (
                        host VARCHAR(255) PRIMARY KEY,
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
                        created_at TIMESTAMPTZ NOT NULL DEFAULT now()
                    );
                  END IF;
                  IF NOT EXISTS (SELECT 1 FROM pg_tables WHERE schemaname = 'public' AND tablename = 'tenant_settings') THEN
                    CREATE TABLE tenant_settings (
                        tenant_id UUID NOT NULL,
                        key VARCHAR(100) NOT NULL,
                        value JSONB NOT NULL,
                        PRIMARY KEY (tenant_id, key),
                        FOREIGN KEY (tenant_id) REFERENCES tenants(id) ON DELETE CASCADE
                    );
                  END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS tenant_settings;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS domains;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS tenants;");
        }
    }
}
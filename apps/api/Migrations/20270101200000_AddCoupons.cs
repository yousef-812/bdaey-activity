using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations;

/// <summary>
/// The coupons the platform hands out: a code, a percentage off the first month, a cap on
/// uses, the last day it works, and a count of how many times it has been used.
///
/// A platform table: it belongs to no tenant, it carries no tenant id, and it has no row
/// level security, because what protects it is the grant - the application role has no
/// privilege on it, and the platform role has exactly what the screen needs. Redemption is
/// the signup flow's job and runs on the platform connection.
/// </summary>
[DbContext(typeof(Tenancy.AppDbContext))]
[Migration("20270101200000_AddCoupons")]
public partial class AddCoupons : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE coupons (
                code text NOT NULL,
                discount_percent integer NOT NULL,
                max_uses integer NOT NULL,
                used_count integer NOT NULL DEFAULT 0,
                expires_on date NOT NULL,
                created_at timestamp with time zone NOT NULL DEFAULT now(),
                created_by uuid NULL,
                note character varying(200) NULL,
                CONSTRAINT "PK_coupons" PRIMARY KEY (code),
                CONSTRAINT "CK_coupons_discount_percent" CHECK (discount_percent BETWEEN 1 AND 100),
                CONSTRAINT "CK_coupons_max_uses" CHECK (max_uses >= 1),
                CONSTRAINT "CK_coupons_used_count" CHECK (used_count >= 0 AND used_count <= max_uses),
                CONSTRAINT "CK_coupons_code" CHECK (code = upper(code) AND char_length(code) BETWEEN 3 AND 40)
            );

            CREATE INDEX ix_coupons_expires_on ON coupons (expires_on);

            -- The platform role issues, lists and redeems; nobody else can see the table.
            -- A database migrated without that role fails here, as the other platform tables do.
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                END IF;

                EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON coupons TO bdaey_platform';
            END
            $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS coupons;");
    }
}

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations;

/// <summary>
/// The people who filled the signup form: a shop name, a name, a phone number, the coupon they
/// typed and what it was worth at that moment, and whether anyone has called them back yet.
///
/// A platform table: an enquiry belongs to no tenant, because nothing is created until the
/// owner has spoken to the person. The application role has no privilege on it; the public
/// submission writes through the platform connection, the same way the coupon check reads.
/// </summary>
[DbContext(typeof(Tenancy.AppDbContext))]
[Migration("20270101210000_AddEnquiries")]
public partial class AddEnquiries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE enquiries (
                id uuid NOT NULL DEFAULT gen_random_uuid(),
                shop_name character varying(120) NOT NULL,
                owner_name character varying(120) NOT NULL,
                phone character varying(16) NOT NULL,
                coupon_code character varying(40) NULL,
                discount_percent integer NULL,
                status character varying(20) NOT NULL DEFAULT 'new',
                created_at timestamp with time zone NOT NULL DEFAULT now(),
                CONSTRAINT "PK_enquiries" PRIMARY KEY (id),
                CONSTRAINT "CK_enquiries_shop_name" CHECK (char_length(btrim(shop_name)) BETWEEN 1 AND 120),
                CONSTRAINT "CK_enquiries_owner_name" CHECK (char_length(btrim(owner_name)) BETWEEN 1 AND 120),
                CONSTRAINT "CK_enquiries_phone" CHECK (char_length(phone) BETWEEN 8 AND 16),
                CONSTRAINT "CK_enquiries_status" CHECK (status IN ('new', 'called', 'opened', 'declined')),
                CONSTRAINT "CK_enquiries_discount"
                    CHECK (discount_percent IS NULL OR (discount_percent BETWEEN 1 AND 100))
            );

            CREATE INDEX ix_enquiries_created_at ON enquiries (created_at);

            -- The platform role writes the public submission and reads the list. Nothing else
            -- may see it: an enquiry is somebody's phone number.
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                END IF;

                EXECUTE 'GRANT SELECT, INSERT, UPDATE ON enquiries TO bdaey_platform';
            END
            $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS enquiries;");
    }
}

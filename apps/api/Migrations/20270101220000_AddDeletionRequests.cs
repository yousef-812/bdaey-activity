using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations;

/// <summary>
/// A shop saying it wants to leave. One pending row per shop: the partial unique index is what
/// makes a second click the same request rather than a second conversation.
///
/// A platform table, because the platform is who acts on it, with the shop it belongs to on the
/// row. That column is `subject_tenant_id`, the name the invoices and tickets use: the row is
/// about a shop rather than owned by one, and the platform has to read it across shops. Nothing here deletes a shop, and nothing in the database does:
/// the deletion is a decision a person makes, later.
/// </summary>
[DbContext(typeof(Tenancy.AppDbContext))]
[Migration("20270101220000_AddDeletionRequests")]
public partial class AddDeletionRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE deletion_requests (
                id uuid NOT NULL DEFAULT gen_random_uuid(),
                subject_tenant_id uuid NOT NULL,
                requested_by uuid NULL,
                reason character varying(500) NULL,
                status character varying(20) NOT NULL DEFAULT 'pending',
                created_at timestamp with time zone NOT NULL DEFAULT now(),
                CONSTRAINT "PK_deletion_requests" PRIMARY KEY (id),
                CONSTRAINT "CK_deletion_requests_status"
                    CHECK (status IN ('pending', 'withdrawn', 'handled'))
            );

            -- One pending request per shop. Asking twice is the same request, not two.
            CREATE UNIQUE INDEX ux_deletion_requests_pending
                ON deletion_requests (subject_tenant_id)
                WHERE status = 'pending';

            CREATE INDEX ix_deletion_requests_created_at ON deletion_requests (created_at);

            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bdaey_platform') THEN
                    RAISE EXCEPTION 'the role bdaey_platform does not exist: create it before migrating';
                END IF;

                EXECUTE 'GRANT SELECT, INSERT, UPDATE ON deletion_requests TO bdaey_platform';
            END
            $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS deletion_requests;");
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceImmutability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // An invoice is a record of what was billed. What it says - the lines, the total,
            // the date it is due, and the shop and number it is addressed to - is fixed when it
            // is issued, and only its state moves afterwards: status, paid_at, reminded_at.
            // The code already only writes those three; this is the rule that keeps it true
            // for the next handler, the next migration and anyone at a psql prompt.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION invoices_are_immutable() RETURNS trigger
                LANGUAGE plpgsql AS $fn$
                BEGIN
                    -- Removing an invoice would take the evidence with it, so the row does not
                    -- go: a record that may be changed by deletion is not a record.
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION
                            'an issued invoice is not deleted: it is a financial record, and a correction is a new document rather than a missing one'
                            USING ERRCODE = 'check_violation';
                    END IF;

                    IF NEW.lines IS DISTINCT FROM OLD.lines
                       OR NEW.total IS DISTINCT FROM OLD.total
                       OR NEW.due_at IS DISTINCT FROM OLD.due_at
                       OR NEW.number IS DISTINCT FROM OLD.number
                       OR NEW.subject_tenant_id IS DISTINCT FROM OLD.subject_tenant_id
                       OR NEW.issued_at IS DISTINCT FROM OLD.issued_at THEN
                        RAISE EXCEPTION
                            'an issued invoice does not change: its lines, total, due date, number and shop are fixed when it is issued'
                            USING ERRCODE = 'check_violation';
                    END IF;

                    RETURN NEW;
                END
                $fn$;

                CREATE TRIGGER invoices_immutable
                    BEFORE UPDATE ON invoices
                    FOR EACH ROW EXECUTE FUNCTION invoices_are_immutable();

                CREATE TRIGGER invoices_immutable_delete
                    BEFORE DELETE ON invoices
                    FOR EACH ROW EXECUTE FUNCTION invoices_are_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER invoices_immutable_delete ON invoices;
                DROP TRIGGER invoices_immutable ON invoices;
                DROP FUNCTION invoices_are_immutable();
                """);
        }
    }
}

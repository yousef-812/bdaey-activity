using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations;

/// <summary>
/// Puts the two prices that were wrong on the terms that are actually in force: 100 EGP a month
/// for a branch beyond the two included, and 500 a month for the Facebook module.
///
/// The seed and the migration that created the table both already say 100 and 500, so a fresh
/// database needs nothing from this. A database that was priced from an older row does, and the
/// rule for fixing it is the one the terms table is built on: a month that has already been
/// invoiced is never rewritten. If the newest row has not been billed yet, its two amounts are
/// corrected; if it has, a new row is added for the month after it with the settled numbers, and
/// every invoice already issued keeps the price it was issued at.
/// </summary>
[DbContext(typeof(Tenancy.AppDbContext))]
[Migration("20270101230000_CorrectBranchAndFacebookPrices")]
public partial class CorrectBranchAndFacebookPrices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            DECLARE
                settled_branch numeric(12,2) := 100.00;
                settled_facebook numeric(12,2) := 500.00;
                current_month date := date_trunc('month', now())::date;
                newest billing_versions%ROWTYPE;
                billed boolean;
                next_month date;
            BEGIN
                SELECT * INTO newest FROM billing_versions ORDER BY effective_month DESC LIMIT 1;

                -- A database with no terms at all: start them at the settled numbers.
                IF newest.id IS NULL THEN
                    INSERT INTO billing_versions (effective_month, base_monthly_price, commission_rate_percent,
                                                  extra_branch_monthly_price, facebook_monthly_price,
                                                  online_grace_days, offline_grace_days)
                    VALUES (current_month, 400.00, 2.00, settled_branch, settled_facebook, 10, 20)
                    ON CONFLICT (effective_month) DO NOTHING;
                    RETURN;
                END IF;

                IF newest.extra_branch_monthly_price = settled_branch
                   AND newest.facebook_monthly_price = settled_facebook THEN
                    RETURN;
                END IF;

                -- Has any invoice been priced from that month's terms?
                SELECT EXISTS (
                    SELECT 1 FROM invoices WHERE period_month = newest.effective_month
                ) INTO billed;

                IF NOT billed THEN
                    UPDATE billing_versions
                    SET extra_branch_monthly_price = settled_branch,
                        facebook_monthly_price = settled_facebook
                    WHERE id = newest.id;
                ELSE
                    next_month := GREATEST((newest.effective_month + interval '1 month')::date, current_month);

                    INSERT INTO billing_versions (effective_month, base_monthly_price, commission_rate_percent,
                                                  extra_branch_monthly_price, facebook_monthly_price,
                                                  online_grace_days, offline_grace_days)
                    VALUES (next_month, newest.base_monthly_price, newest.commission_rate_percent,
                            settled_branch, settled_facebook, newest.online_grace_days, newest.offline_grace_days)
                    ON CONFLICT (effective_month) DO NOTHING;
                END IF;
            END
            $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The numbers this corrected are not knowable here: a row it edited was wrong, and a row
        // it added is the only record of what the terms should be. Undoing it would put a wrong
        // price back, so it does nothing.
    }
}

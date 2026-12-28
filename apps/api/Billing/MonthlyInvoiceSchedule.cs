using System.Globalization;

namespace Bdaey.Api.Billing;

/// <summary>
/// Which month the scheduled run bills.
///
/// The run is not triggered once a year on a date: it fires every day, and the month it
/// bills is the one before the month it is standing in. On the first day of a month that is
/// the month that just ended, which is the month whose commission and branch count are
/// finally known; on any later day of the month it is the same month again, and the run
/// finds the invoice already there and leaves it alone.
///
/// That is the point of doing it this way rather than gating on the day of the month: a
/// container that restarts at 23:50 on the last day of the month, or that is down for the
/// whole first day, still bills the month as soon as it comes back, and a run that happens
/// twice bills once.
///
/// The clock is the server's, in UTC, like the rest of the platform's month arithmetic: a
/// month boundary that moved with each shop's timezone would bill two shops from the same
/// month differently.
/// </summary>
public static class MonthlyInvoiceSchedule
{
    /// <summary>The month a run standing at <paramref name="now"/> bills.</summary>
    public static DateOnly MonthToBill(DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        return new DateOnly(utc.Year, utc.Month, 1).AddMonths(-1);
    }

    /// <summary>
    /// "2026-11" as the first day of that month, for the operator who has to bill a month
    /// by hand. Anything that is not exactly a year and a month is refused, and so is a
    /// month that is not the first of a month by construction.
    /// </summary>
    public static bool TryParseMonth(string? text, out DateOnly month)
    {
        month = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (!DateOnly.TryParseExact(
                text.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        month = new DateOnly(parsed.Year, parsed.Month, 1);
        return true;
    }
}

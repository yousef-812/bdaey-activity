using Bdaey.Api.Billing;
using Xunit;

namespace Bdaey.Api.Tests.Billing;

/// <summary>
/// Which month the scheduled run bills, and nothing else: the run itself is tested against a
/// real database elsewhere. These are the dates that go wrong in production if nobody looks at
/// them — the first minutes of a new year, the last minutes of a month, and a month the
/// operator names by hand.
/// </summary>
public sealed class MonthlyInvoiceScheduleTests
{
    [Theory]
    // The ordinary case: any day of a month bills the month before it.
    [InlineData("2026-12-15T10:00:00Z", "2026-11-01")]
    [InlineData("2027-03-31T23:59:59Z", "2027-02-01")]
    // The first minute of a month bills the month that just ended.
    [InlineData("2027-01-01T00:00:01Z", "2026-12-01")]
    [InlineData("2027-03-01T00:00:01Z", "2027-02-01")]
    // A year boundary, both directions.
    [InlineData("2027-01-31T23:59:59Z", "2026-12-01")]
    [InlineData("2026-01-01T00:00:01Z", "2025-12-01")]
    public void A_Run_Bills_The_Month_Before_The_One_It_Stands_In(string now, string expected)
    {
        var month = MonthlyInvoiceSchedule.MonthToBill(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), month);
    }

    [Fact]
    public void The_Month_It_Bills_Is_Always_The_First_Of_A_Month()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var day = 0; day < 400; day++)
        {
            var month = MonthlyInvoiceSchedule.MonthToBill(start.AddDays(day));
            Assert.Equal(1, month.Day);
        }
    }

    [Theory]
    [InlineData("2026-11", 2026, 11)]
    [InlineData(" 2027-02 ", 2027, 2)]
    public void A_Month_By_Hand_Is_A_Year_And_A_Month(string text, int year, int month)
    {
        Assert.True(MonthlyInvoiceSchedule.TryParseMonth(text, out var parsed));
        Assert.Equal(new DateOnly(year, month, 1), parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("2026-11-01")]
    [InlineData("11-2026")]
    [InlineData("November")]
    [InlineData(null)]
    public void Anything_Else_Is_Refused(string? text)
    {
        Assert.False(MonthlyInvoiceSchedule.TryParseMonth(text, out var parsed));
        Assert.Equal(default, parsed);
    }
}

using BillReminder.Core;
using static BillReminder.Core.Tests.Make;

namespace BillReminder.Core.Tests;

public class RecurrenceTests
{
    private static List<DateOnly> Sequence(Recurrence r, DateOnly anchor, int count)
    {
        var list = new List<DateOnly> { anchor };
        var current = anchor;
        for (int i = 1; i < count; i++)
        {
            current = r.NextAfter(anchor, current)!.Value;
            list.Add(current);
        }
        return list;
    }

    [Fact]
    public void Monthly_on_the_31st_returns_to_the_31st_after_short_months()
    {
        var dates = Sequence(Recurrence.Of(RecurrenceKind.Monthly), D(2026, 1, 31), 6);
        Assert.Equal([D(2026, 1, 31), D(2026, 2, 28), D(2026, 3, 31), D(2026, 4, 30), D(2026, 5, 31), D(2026, 6, 30)], dates);
    }

    [Fact]
    public void Monthly_on_the_30th_handles_february_in_a_leap_year()
    {
        var dates = Sequence(Recurrence.Of(RecurrenceKind.Monthly), D(2028, 1, 30), 3);
        Assert.Equal([D(2028, 1, 30), D(2028, 2, 29), D(2028, 3, 30)], dates);
    }

    [Fact]
    public void Weekly_and_biweekly_step_by_7_and_14_days()
    {
        Assert.Equal([D(2026, 12, 1), D(2026, 12, 8), D(2026, 12, 15)], Sequence(Recurrence.Of(RecurrenceKind.Weekly), D(2026, 12, 1), 3));
        Assert.Equal([D(2026, 12, 25), D(2027, 1, 8), D(2027, 1, 22)], Sequence(Recurrence.Of(RecurrenceKind.BiWeekly), D(2026, 12, 25), 3));
    }

    [Fact]
    public void Every_two_months_crosses_the_year()
    {
        var dates = Sequence(Recurrence.Of(RecurrenceKind.EveryTwoMonths), D(2026, 11, 15), 4);
        Assert.Equal([D(2026, 11, 15), D(2027, 1, 15), D(2027, 3, 15), D(2027, 5, 15)], dates);
    }

    [Fact]
    public void Yearly_on_leap_day_uses_feb_28_then_returns_to_feb_29()
    {
        var dates = Sequence(Recurrence.Of(RecurrenceKind.Yearly), D(2028, 2, 29), 5);
        Assert.Equal([D(2028, 2, 29), D(2029, 2, 28), D(2030, 2, 28), D(2031, 2, 28), D(2032, 2, 29)], dates);
    }

    [Theory]
    [InlineData(10, RecurrenceUnit.Days, 2026, 12, 11)]
    [InlineData(3, RecurrenceUnit.Weeks, 2026, 12, 22)]
    [InlineData(3, RecurrenceUnit.Months, 2027, 3, 1)]
    [InlineData(2, RecurrenceUnit.Years, 2028, 12, 1)]
    public void Custom_intervals(int interval, RecurrenceUnit unit, int y, int m, int d)
    {
        var r = Recurrence.Custom(interval, unit);
        Assert.Equal(D(y, m, d), r.NextAfter(D(2026, 12, 1), D(2026, 12, 1)));
    }

    [Fact]
    public void One_time_has_no_next_date()
    {
        Assert.Null(Recurrence.Of(RecurrenceKind.OneTime).NextAfter(D(2026, 12, 1), D(2026, 12, 1)));
    }

    [Fact]
    public void Next_after_a_far_later_date_jumps_directly_to_the_right_occurrence()
    {
        var r = Recurrence.Of(RecurrenceKind.Monthly);
        Assert.Equal(D(2031, 7, 31), r.NextAfter(D(2026, 1, 31), D(2031, 7, 1)));
        Assert.Equal(D(2031, 8, 31), r.NextAfter(D(2026, 1, 31), D(2031, 7, 31)));
        Assert.Equal(D(2026, 1, 31), r.NextAfter(D(2026, 1, 31), D(2025, 6, 1)));
    }

    [Fact]
    public void Occurrences_list_is_bounded_and_inclusive()
    {
        var r = Recurrence.Of(RecurrenceKind.Weekly);
        var dates = r.Occurrences(D(2026, 12, 1), D(2026, 12, 1), D(2026, 12, 29)).ToList();
        Assert.Equal(5, dates.Count);
        Assert.Equal(D(2026, 12, 29), dates[^1]);
    }

    [Theory]
    [InlineData(RecurrenceKind.OneTime, "One time")]
    [InlineData(RecurrenceKind.BiWeekly, "Every 2 weeks")]
    [InlineData(RecurrenceKind.EveryTwoMonths, "Every 2 months")]
    public void Describe(RecurrenceKind kind, string expected) => Assert.Equal(expected, Recurrence.Of(kind).Describe());

    [Fact]
    public void Describe_custom()
    {
        Assert.Equal("Every 3 months", Recurrence.Custom(3, RecurrenceUnit.Months).Describe());
        Assert.Equal("Every day", Recurrence.Custom(1, RecurrenceUnit.Days).Describe());
    }
}

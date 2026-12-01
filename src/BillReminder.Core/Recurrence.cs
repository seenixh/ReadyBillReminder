using System.Text.Json.Serialization;

namespace BillReminder.Core;

public enum RecurrenceKind
{
    OneTime,
    Weekly,
    BiWeekly,
    Monthly,
    EveryTwoMonths,
    Yearly,
    Custom,
}

public enum RecurrenceUnit
{
    Days,
    Weeks,
    Months,
    Years,
}

/// <summary>How often a bill repeats, plus the date math for its schedule.</summary>
public sealed class Recurrence
{
    private const int MaxIterations = 5000;

    public RecurrenceKind Kind { get; set; } = RecurrenceKind.Monthly;

    /// <summary>Only used when <see cref="Kind"/> is <see cref="RecurrenceKind.Custom"/>.</summary>
    public int Interval { get; set; } = 1;

    /// <summary>Only used when <see cref="Kind"/> is <see cref="RecurrenceKind.Custom"/>.</summary>
    public RecurrenceUnit Unit { get; set; } = RecurrenceUnit.Months;

    public static Recurrence Of(RecurrenceKind kind) => new() { Kind = kind };

    public static Recurrence Custom(int interval, RecurrenceUnit unit) =>
        new() { Kind = RecurrenceKind.Custom, Interval = interval, Unit = unit };

    [JsonIgnore]
    public bool IsRecurring => Kind != RecurrenceKind.OneTime;

    public (RecurrenceUnit Unit, int Interval) Effective() => Kind switch
    {
        RecurrenceKind.Weekly => (RecurrenceUnit.Weeks, 1),
        RecurrenceKind.BiWeekly => (RecurrenceUnit.Weeks, 2),
        RecurrenceKind.Monthly => (RecurrenceUnit.Months, 1),
        RecurrenceKind.EveryTwoMonths => (RecurrenceUnit.Months, 2),
        RecurrenceKind.Yearly => (RecurrenceUnit.Years, 1),
        RecurrenceKind.Custom => (Unit, Math.Max(1, Interval)),
        _ => throw new InvalidOperationException("A one-time bill does not repeat."),
    };

    public Recurrence Clone() => new() { Kind = Kind, Interval = Interval, Unit = Unit };

    public bool SameAs(Recurrence? other) =>
        other is not null
        && Kind == other.Kind
        && (Kind != RecurrenceKind.Custom || (Interval == other.Interval && Unit == other.Unit));

    public string Describe()
    {
        switch (Kind)
        {
            case RecurrenceKind.OneTime: return "One time";
            case RecurrenceKind.Weekly: return "Weekly";
            case RecurrenceKind.BiWeekly: return "Every 2 weeks";
            case RecurrenceKind.Monthly: return "Monthly";
            case RecurrenceKind.EveryTwoMonths: return "Every 2 months";
            case RecurrenceKind.Yearly: return "Yearly";
        }

        var (unit, interval) = Effective();
        var singular = unit switch
        {
            RecurrenceUnit.Days => "day",
            RecurrenceUnit.Weeks => "week",
            RecurrenceUnit.Months => "month",
            _ => "year",
        };
        return interval == 1 ? $"Every {singular}" : $"Every {interval} {singular}s";
    }

    /// <summary>The occurrence <paramref name="index"/> steps after <paramref name="anchor"/>.</summary>
    public DateOnly OccurrenceAt(DateOnly anchor, int index)
    {
        var (unit, interval) = Effective();
        return unit switch
        {
            RecurrenceUnit.Days => anchor.AddDays(index * interval),
            RecurrenceUnit.Weeks => anchor.AddDays(index * interval * 7),
            // AddMonths/AddYears clamp to the last day of a short month (Jan 31 + 1 month = Feb 28),
            // and because we always add from the anchor the following month returns to the 31st.
            RecurrenceUnit.Months => anchor.AddMonths(index * interval),
            _ => anchor.AddYears(index * interval),
        };
    }

    /// <summary>
    /// The first occurrence strictly after <paramref name="after"/>, or null for a one-time bill
    /// (or a date beyond the calendar's range).
    /// </summary>
    public DateOnly? NextAfter(DateOnly anchor, DateOnly after)
    {
        if (!IsRecurring) return null;
        if (anchor > after) return anchor;

        try
        {
            var (unit, interval) = Effective();
            int estimate = unit switch
            {
                RecurrenceUnit.Days => (after.DayNumber - anchor.DayNumber) / interval,
                RecurrenceUnit.Weeks => (after.DayNumber - anchor.DayNumber) / (interval * 7),
                RecurrenceUnit.Months => ((after.Year - anchor.Year) * 12 + after.Month - anchor.Month) / interval,
                _ => (after.Year - anchor.Year) / interval,
            };

            // Start one step early (always on or before 'after'), then walk forward.
            int index = Math.Max(0, estimate - 1);
            for (int guard = 0; guard < MaxIterations; guard++, index++)
            {
                var candidate = OccurrenceAt(anchor, index);
                if (candidate > after) return candidate;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // Past year 9999.
        }

        return null;
    }

    /// <summary>
    /// <paramref name="first"/> followed by every later occurrence, up to and including <paramref name="through"/>.
    /// </summary>
    public IEnumerable<DateOnly> Occurrences(DateOnly anchor, DateOnly first, DateOnly through)
    {
        if (first > through) yield break;
        yield return first;
        if (!IsRecurring) yield break;

        var current = first;
        for (int guard = 0; guard < MaxIterations; guard++)
        {
            var next = NextAfter(anchor, current);
            if (next is null || next.Value > through) yield break;
            yield return next.Value;
            current = next.Value;
        }
    }
}

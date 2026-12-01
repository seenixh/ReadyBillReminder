namespace BillReminder.Core;

public enum BillStatus
{
    /// <summary>Not due yet and the reminder hasn't started.</summary>
    Upcoming,
    /// <summary>The reminder has started; due in the future.</summary>
    Reminding,
    DueToday,
    Overdue,
    /// <summary>A one-time bill that has been paid.</summary>
    Paid,
    /// <summary>A bill the user has hidden (no longer pays): no reminders.</summary>
    Hidden,
}

public enum GlowLevel
{
    None,
    Due,
    Overdue,
}

/// <summary>Pure date/time rules for a bill. Everything is in the user's local time.</summary>
public static class BillSchedule
{
    public static TimeOnly RemindTimeOf(Bill bill, AppSettings settings) =>
        bill.RemindTime ?? settings.DefaultRemindTime;

    public static DateOnly ReminderDate(Bill bill) => bill.DueDate.AddDays(-bill.RemindDaysBefore);

    /// <summary>The moment the reminder for the current due date starts.</summary>
    public static DateTime ReminderInstant(Bill bill, AppSettings settings) =>
        ReminderDate(bill).ToDateTime(RemindTimeOf(bill, settings));

    /// <summary>True from the reminder moment until the bill is paid (never for a hidden bill).</summary>
    public static bool IsAlerting(Bill bill, AppSettings settings, DateTime now) =>
        !bill.IsCompleted && !bill.IsHidden && now >= ReminderInstant(bill, settings);

    public static BillStatus StatusOf(Bill bill, AppSettings settings, DateTime now)
    {
        if (bill.IsHidden) return BillStatus.Hidden;
        if (bill.IsCompleted) return BillStatus.Paid;

        var today = DateOnly.FromDateTime(now);
        if (bill.DueDate < today) return BillStatus.Overdue;
        if (bill.DueDate == today) return BillStatus.DueToday;
        return now >= ReminderInstant(bill, settings) ? BillStatus.Reminding : BillStatus.Upcoming;
    }

    /// <summary>Whether a bill belongs in the "Due now" list.</summary>
    public static bool IsDueNow(BillStatus status) =>
        status is BillStatus.Reminding or BillStatus.DueToday or BillStatus.Overdue;

    public static int DaysUntilDue(Bill bill, DateOnly today) => bill.DueDate.DayNumber - today.DayNumber;
}

public enum CalendarEntryKind
{
    /// <summary>An occurrence that has been paid.</summary>
    Paid,
    /// <summary>The bill's current (unpaid) due date.</summary>
    Current,
    /// <summary>A future occurrence of a repeating bill.</summary>
    Projected,
}

public sealed record CalendarEntry(DateOnly Date, Bill Bill, CalendarEntryKind Kind, BillStatus Status, Payment? Payment);

public static class BillCalendar
{
    /// <summary>All paid, current, and projected bill dates between <paramref name="from"/> and <paramref name="through"/>.</summary>
    public static List<CalendarEntry> GetEntries(
        IEnumerable<Bill> bills, AppSettings settings, DateTime now, DateOnly from, DateOnly through)
    {
        var entries = new List<CalendarEntry>();
        foreach (var bill in bills)
        {
            if (bill.IsHidden) continue;

            foreach (var payment in bill.Payments)
            {
                if (payment.DueDate >= from && payment.DueDate <= through)
                    entries.Add(new CalendarEntry(payment.DueDate, bill, CalendarEntryKind.Paid, BillStatus.Paid, payment));
            }

            if (bill.IsCompleted) continue;

            if (bill.DueDate >= from && bill.DueDate <= through)
                entries.Add(new CalendarEntry(bill.DueDate, bill, CalendarEntryKind.Current, BillSchedule.StatusOf(bill, settings, now), null));

            if (!bill.Recurrence.IsRecurring) continue;

            // Jump straight to the first future occurrence inside the range.
            var after = bill.DueDate >= from ? bill.DueDate : from.AddDays(-1);
            var start = bill.Recurrence.NextAfter(bill.AnchorDate, after);
            if (start is null) continue;

            foreach (var date in bill.Recurrence.Occurrences(bill.AnchorDate, start.Value, through))
                entries.Add(new CalendarEntry(date, bill, CalendarEntryKind.Projected, BillStatus.Upcoming, null));
        }

        return entries
            .OrderBy(e => e.Date)
            .ThenBy(e => e.Kind == CalendarEntryKind.Paid ? 1 : 0)
            .ThenBy(e => e.Bill.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}

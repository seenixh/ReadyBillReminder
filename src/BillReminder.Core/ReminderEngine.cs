namespace BillReminder.Core;

/// <summary>A reminder that should be shown to the user right now.</summary>
public sealed record ReminderNotice(Bill Bill, BillStatus Status, bool IsFirstNotice);

/// <summary>
/// Decides when reminders fire. It is evaluated against the wall clock on every check (not driven by
/// long-running timers), so it keeps working across sleep, hibernate, clock changes, and restarts:
/// a reminder that came due while the PC was off fires on the next check.
/// </summary>
public static class ReminderEngine
{
    /// <summary>
    /// Returns the notices to show now and records them in each bill's <see cref="ReminderState"/>.
    /// Rules, for an unpaid bill whose reminder moment has passed:
    /// <list type="bullet">
    /// <item>The first notice for a due date fires as soon as possible (immediately if it was missed).</item>
    /// <item>After that, at most one notice per calendar day, at the reminder time:
    /// every day if "repeat daily" is on, otherwise only on the due date itself.</item>
    /// </list>
    /// </summary>
    public static List<ReminderNotice> Evaluate(IEnumerable<Bill> bills, AppSettings settings, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var timeOfDay = TimeOnly.FromDateTime(now);
        var notices = new List<ReminderNotice>();

        foreach (var bill in bills)
        {
            if (!BillSchedule.IsAlerting(bill, settings, now)) continue;

            var state = bill.Reminder;
            bool first = state.NotifiedForDue != bill.DueDate;
            bool repeat = !first
                && state.LastNotifiedOn != today
                && timeOfDay >= BillSchedule.RemindTimeOf(bill, settings)
                && (settings.RepeatDailyUntilPaid || today == bill.DueDate);

            if (!first && !repeat) continue;

            state.NotifiedForDue = bill.DueDate;
            state.LastNotifiedOn = today;
            state.LastNotifiedAt = now;
            notices.Add(new ReminderNotice(bill, BillSchedule.StatusOf(bill, settings, now), first));
        }

        return notices;
    }

    /// <summary>
    /// A bill glows from its reminder moment until it's paid. Dismissing the glow silences it
    /// until that bill's next notice.
    /// </summary>
    public static bool IsGlowing(Bill bill, AppSettings settings, DateTime now)
    {
        if (!BillSchedule.IsAlerting(bill, settings, now)) return false;

        var state = bill.Reminder;
        bool dismissed = state.GlowDismissedForDue == bill.DueDate
            && state.GlowDismissedAt is { } dismissedAt
            && (state.LastNotifiedAt is null || dismissedAt >= state.LastNotifiedAt.Value);
        return !dismissed;
    }

    public static GlowLevel GlowLevelOf(IEnumerable<Bill> bills, AppSettings settings, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var level = GlowLevel.None;
        foreach (var bill in bills)
        {
            if (!IsGlowing(bill, settings, now)) continue;
            if (bill.DueDate < today) return GlowLevel.Overdue;
            level = GlowLevel.Due;
        }
        return level;
    }

    /// <summary>Stops the glow for every bill that is glowing now. Returns how many were dismissed.</summary>
    public static int DismissGlow(IEnumerable<Bill> bills, AppSettings settings, DateTime now)
    {
        int count = 0;
        foreach (var bill in bills)
        {
            if (!IsGlowing(bill, settings, now)) continue;
            bill.Reminder.GlowDismissedForDue = bill.DueDate;
            bill.Reminder.GlowDismissedAt = now;
            count++;
        }
        return count;
    }
}

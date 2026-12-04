using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using BillReminder.Core;

namespace BillReminder.App;

internal static class Palette
{
    public static Brush Get(string key) => (Brush)Application.Current.FindResource(key);

    public static Brush Foreground(BillStatus status) => status switch
    {
        BillStatus.Overdue => Get("OverdueFg"),
        BillStatus.DueToday => Get("DueTodayFg"),
        BillStatus.Reminding => Get("RemindFg"),
        BillStatus.Paid => Get("PaidFg"),
        BillStatus.Hidden => Get("ProjectedFg"),
        _ => Get("UpcomingFg"),
    };

    public static Brush Background(BillStatus status) => status switch
    {
        BillStatus.Overdue => Get("OverdueBg"),
        BillStatus.DueToday => Get("DueTodayBg"),
        BillStatus.Reminding => Get("RemindBg"),
        BillStatus.Paid => Get("PaidBg"),
        BillStatus.Hidden => Get("ProjectedBg"),
        _ => Get("UpcomingBg"),
    };
}

/// <summary>One bill in the "Due now" or "Upcoming" list (or the reminder pop-up).</summary>
public sealed class BillRowVm
{
    public required Bill Bill { get; init; }
    public required string Name { get; init; }
    public string AmountText { get; init; } = "";
    public bool HasAmount => AmountText.Length > 0;
    public string DueText { get; init; } = "";
    public string DateSuffix { get; init; } = "";

    /// <summary>" · Nov 26": the due date without the weekday, for tight spaces like the desktop widget.</summary>
    public string CompactDateSuffix { get; init; } = "";

    /// <summary>"Paid $55.00 on Nov 3": shown when the bill was paid recently and an amount was entered.</summary>
    public string PaymentText { get; init; } = "";
    public bool HasPayment => PaymentText.Length > 0;
    public required Brush StatusForeground { get; init; }
    public required Brush StatusBackground { get; init; }
    public double RowOpacity { get; init; } = 1;
    public string ToolTip { get; init; } = "";

    /// <summary>Every recorded payment, newest first (shown when the bill is clicked in Upcoming).</summary>
    public IReadOnlyList<PaymentRowVm> PaymentHistory { get; init; } = [];
    public bool HasPaymentHistory => PaymentHistory.Count > 0;
    public bool HasNoPaymentHistory => PaymentHistory.Count == 0;

    /// <summary>"3 payments · $165.00 total"</summary>
    public string HistorySummary { get; init; } = "";

    /// <summary>A payment counts as "recent" (and is shown under the due date) for this many days.</summary>
    public const int RecentPaymentDays = 31;

    public static BillRowVm Create(Bill bill, AppSettings settings, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var status = BillSchedule.StatusOf(bill, settings, now);
        var lastPaid = LastPaid(bill);
        bool isPaid = status == BillStatus.Paid;
        bool isHidden = status == BillStatus.Hidden;

        bool showPayment = !isHidden && lastPaid is { AmountPaid: not null }
            && (isPaid || lastPaid.PaidOn >= today.AddDays(-RecentPaymentDays));
        var paymentText = showPayment
            ? $"Paid {BillText.Amount(lastPaid!.AmountPaid)} on {BillText.CompactDate(lastPaid.PaidOn, today)}"
            : "";

        var remindAt = BillSchedule.ReminderInstant(bill, settings);
        var lastPaidLine = lastPaid is null ? "" :
            $"\nLast paid {BillText.LongDate(lastPaid.PaidOn)}{AmountSuffix(lastPaid.AmountPaid, " · ")}";
        var tip = isHidden
            ? $"{bill.Name}\nHidden: no reminders. Right-click › Unhide to bring it back.{lastPaidLine}"
            : isPaid
            ? $"{bill.Name}\nPaid (was due {BillText.LongDate(bill.DueDate)}){lastPaidLine}"
            : $"{bill.Name}{AmountSuffix(bill.AmountToPay, " · ")}\n{BillText.DueText(bill.DueDate, today)} ({BillText.LongDate(bill.DueDate)})\n" +
              $"Reminder: {BillText.LongDate(DateOnly.FromDateTime(remindAt))} at {BillText.Time(TimeOnly.FromDateTime(remindAt))}" +
              lastPaidLine + "\n" +
              bill.Recurrence.Describe() + " · " +
              BillText.NotifySetting(bill.RemindDaysBefore, bill.RemindTime, settings.DefaultRemindTime);

        var history = bill.Payments
            .OrderByDescending(p => p.PaidOn)
            .ThenByDescending(p => p.RecordedAt)
            .Select(p => new PaymentRowVm
            {
                Bill = bill,
                CanUndo = ReferenceEquals(p, bill.LastPayment),
                DateText = BillText.LongDate(p.PaidOn),
                AmountText = BillText.Amount(p.AmountPaid),
                ToolTip = $"Paid {BillText.LongDate(p.PaidOn)} for the bill due {BillText.LongDate(p.DueDate)}",
            })
            .ToList();
        decimal totalPaid = bill.Payments.Sum(p => p.AmountPaid ?? 0);
        var historySummary = history.Count == 0 ? "" :
            (history.Count == 1 ? "1 payment" : $"{history.Count} payments") +
            (totalPaid > 0 ? " · " + BillText.Amount(totalPaid) + " total" : "");

        return new BillRowVm
        {
            Bill = bill,
            Name = bill.Name,
            AmountText = BillText.Amount(bill.AmountToPay),
            DueText = isHidden ? "Hidden" : isPaid ? "Paid ✓" : BillText.DueText(bill.DueDate, today),
            DateSuffix = isHidden
                ? (bill.HiddenOn is { } hiddenOn ? " since " + BillText.CompactDate(hiddenOn, today) : "") + " · no reminders"
                : (isPaid ? " · was due " : " · ") + BillText.ShortDate(bill.DueDate, today),
            CompactDateSuffix = " · " + BillText.CompactDate(bill.DueDate, today),
            PaymentText = paymentText,
            PaymentHistory = history,
            HistorySummary = historySummary,
            StatusForeground = Palette.Foreground(status),
            StatusBackground = Palette.Background(status),
            RowOpacity = isHidden ? 0.6 : isPaid ? 0.75 : 1,
            ToolTip = tip,
        };
    }

    /// <summary>The payment with the latest "paid on" date.</summary>
    public static Payment? LastPaid(Bill bill) =>
        bill.Payments.OrderBy(p => p.PaidOn).ThenBy(p => p.RecordedAt).LastOrDefault();

    private static string AmountSuffix(decimal? amount, string separator = ", ") =>
        amount is null ? "" : separator + BillText.Amount(amount);
}

/// <summary>
/// A bill that's due, as the desktop widget shows it: "Pay", then the amount due. Pointing at the bill shows a
/// "Due" button when there's no amount yet; clicking it (or the amount) turns it into a box to type the amount in.
/// </summary>
public sealed class WidgetBillVm : INotifyPropertyChanged
{
    private bool _isHovered, _isEditing, _hasError;
    private string _editText = "";

    public required BillRowVm Row { get; init; }

    public Bill Bill => Row.Bill;
    public bool HasAmount => Row.HasAmount;
    public string SlotText => HasAmount ? Row.AmountText : "Due";
    public string SlotToolTip => HasAmount ? "Amount due. Click to change it." : "Enter the amount due";

    /// <summary>True while the mouse is over the bill.</summary>
    public bool IsHovered
    {
        get => _isHovered;
        set { if (Set(ref _isHovered, value)) Notify(nameof(ShowSlot), nameof(SlotBorder)); }
    }

    /// <summary>True while the amount due is being typed in.</summary>
    public bool IsEditing
    {
        get => _isEditing;
        set { if (Set(ref _isEditing, value)) Notify(nameof(ShowSlot)); }
    }

    public string EditText
    {
        get => _editText;
        set { if (Set(ref _editText, value ?? "")) HasError = false; }
    }

    /// <summary>The typed amount isn't a number.</summary>
    public bool HasError
    {
        get => _hasError;
        set => Set(ref _hasError, value);
    }

    /// <summary>The amount (or "Due") shows beside "Pay" when there's an amount, or while pointing at the bill.</summary>
    public bool ShowSlot => !IsEditing && (HasAmount || IsHovered);

    /// <summary>Outlined like a button only while pointing at the bill; otherwise the amount reads as plain text.</summary>
    public Brush SlotBorder => IsHovered ? Row.StatusForeground : Brushes.Transparent;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify(params string[] names)
    {
        foreach (var name in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>One day in the desktop widget's mini calendar.</summary>
public sealed class MiniDayVm
{
    public required DateOnly Date { get; init; }
    public required bool InMonth { get; init; }
    public required bool IsToday { get; init; }
    public required bool HasUnpaid { get; init; }
    public required bool HasPaid { get; init; }
    public required IReadOnlyList<DayLineVm> Lines { get; init; }
    public string DayText => Date.Day.ToString();
    public Brush BadgeBackground => IsToday ? Palette.Get("Accent") : Brushes.Transparent;
    public Brush DayForeground => IsToday ? Palette.Get("OnAccent") : InMonth ? Palette.Get("TextPrimary") : Palette.Get("TextMuted");
    public FontWeight DayWeight => IsToday ? FontWeights.Bold : FontWeights.Normal;
    public double DotOpacity => InMonth ? 1 : 0.55;
    public string AutomationName =>
        $"{BillText.LongDate(Date)}: {Lines.Count(l => !l.IsPaid)} unpaid, {Lines.Count(l => l.IsPaid)} paid";

    public static MiniDayVm Create(DateOnly date, bool inMonth, DateOnly today, List<CalendarEntry> entries) => new()
    {
        Date = date,
        InMonth = inMonth,
        IsToday = date == today,
        HasUnpaid = entries.Any(e => e.Kind != CalendarEntryKind.Paid),
        HasPaid = entries.Any(e => e.Kind == CalendarEntryKind.Paid),
        Lines = entries.Select(e => DayLineVm.Create(e, today)).ToList(),
    };
}

/// <summary>One bill in the hover pop-up of a mini-calendar day.</summary>
public sealed class DayLineVm
{
    public required string Name { get; init; }
    public required string Detail { get; init; }
    public required bool IsPaid { get; init; }
    public required Brush Dot { get; init; }

    public static DayLineVm Create(CalendarEntry entry, DateOnly today)
    {
        var bill = entry.Bill;
        if (entry is { Kind: CalendarEntryKind.Paid, Payment: { } payment })
        {
            var paidAmount = payment.AmountPaid is null ? "" : $" · {BillText.Amount(payment.AmountPaid)}";
            return new DayLineVm
            {
                Name = bill.Name,
                Detail = $"{paidAmount} — paid {BillText.CompactDate(payment.PaidOn, today)}",
                IsPaid = true,
                Dot = Palette.Get("PaidDot"),
            };
        }

        // The current due date uses the amount due entered for it; later ones the usual amount.
        var expected = entry.Kind == CalendarEntryKind.Current ? bill.AmountToPay : bill.Amount;
        var amount = expected is null ? "" : $" · {BillText.Amount(expected)}";
        var status = entry.Status switch
        {
            BillStatus.Overdue => "overdue",
            BillStatus.DueToday => "due today",
            _ => "due",
        };
        return new DayLineVm { Name = bill.Name, Detail = $"{amount} — {status}", IsPaid = false, Dot = Palette.Get("UnpaidDot") };
    }
}

/// <summary>One line of a bill's payment history.</summary>
public sealed class PaymentRowVm
{
    public required Bill Bill { get; init; }

    /// <summary>True for the most recently recorded payment, the one "Undo" removes.</summary>
    public bool CanUndo { get; init; }
    public required string DateText { get; init; }

    /// <summary>Empty when no amount was entered.</summary>
    public required string AmountText { get; init; }
    public required string ToolTip { get; init; }
}

public sealed class ChipVm
{
    public required CalendarEntry Entry { get; init; }
    public required string Label { get; init; }
    public required Brush Background { get; init; }
    public required Brush Foreground { get; init; }
    public required string ToolTip { get; init; }

    public static ChipVm Create(CalendarEntry entry, DateOnly today)
    {
        var bill = entry.Bill;
        var expected = entry.Kind == CalendarEntryKind.Current ? bill.AmountToPay : bill.Amount;
        var amount = expected is null ? "" : " · " + BillText.Amount(expected);
        return entry.Kind switch
        {
            CalendarEntryKind.Paid => new ChipVm
            {
                Entry = entry,
                Label = "✓ " + bill.Name,
                Background = Palette.Get("PaidBg"),
                Foreground = Palette.Get("PaidFg"),
                ToolTip = $"{bill.Name}\nPaid {BillText.LongDate(entry.Payment!.PaidOn)}" +
                          (entry.Payment.AmountPaid is null ? "" : " · " + BillText.Amount(entry.Payment.AmountPaid)),
            },
            CalendarEntryKind.Projected => new ChipVm
            {
                Entry = entry,
                Label = bill.Name,
                Background = Palette.Get("ProjectedBg"),
                Foreground = Palette.Get("ProjectedFg"),
                ToolTip = $"{bill.Name}{amount}\nComing up {BillText.LongDate(entry.Date)} ({bill.Recurrence.Describe().ToLowerInvariant()})",
            },
            _ => new ChipVm
            {
                Entry = entry,
                Label = bill.Name,
                Background = Palette.Background(entry.Status),
                Foreground = Palette.Foreground(entry.Status),
                ToolTip = $"{bill.Name}{amount}\n{BillText.DueText(entry.Date, today)} · {BillText.LongDate(entry.Date)}",
            },
        };
    }
}

public sealed class CalendarDayVm
{
    public required DateOnly Date { get; init; }
    public required bool InMonth { get; init; }
    public required bool IsToday { get; init; }
    public required List<CalendarEntry> Entries { get; init; }
    public required List<ChipVm> Chips { get; init; }
    public string DayText => Date.Day.ToString();
    public string MoreText { get; init; } = "";
    public bool HasMore => MoreText.Length > 0;
    public Brush Background => IsToday ? Palette.Get("TodayCellBg") : InMonth ? Palette.Get("CardBg") : Palette.Get("OtherMonthCellBg");
    public Brush BadgeBackground => IsToday ? Palette.Get("Accent") : Brushes.Transparent;
    public Brush DayForeground => IsToday ? Palette.Get("OnAccent") : InMonth ? Palette.Get("TextPrimary") : Palette.Get("TextMuted");
    public FontWeight DayWeight => IsToday ? FontWeights.Bold : FontWeights.SemiBold;
    public double ChipOpacity => InMonth ? 1 : 0.6;
    public string ToolTip => Entries.Count == 0 ? $"{BillText.LongDate(Date)}\nClick to add a bill due this day" : BillText.LongDate(Date);

    public static CalendarDayVm Create(DateOnly date, bool inMonth, DateOnly today, List<CalendarEntry> entries, int capacity)
    {
        capacity = Math.Max(1, capacity);
        int shown = entries.Count <= capacity ? entries.Count : Math.Max(1, capacity - 1);
        return new CalendarDayVm
        {
            Date = date,
            InMonth = inMonth,
            IsToday = date == today,
            Entries = entries,
            Chips = entries.Take(shown).Select(e => ChipVm.Create(e, today)).ToList(),
            MoreText = entries.Count > shown ? $"+{entries.Count - shown} more" : "",
        };
    }
}

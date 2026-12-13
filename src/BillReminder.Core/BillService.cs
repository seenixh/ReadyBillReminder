namespace BillReminder.Core;

public interface IClock
{
    DateTime Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime Now => DateTime.Now;
}

/// <summary>What the user typed into the add/edit form.</summary>
public sealed class BillInput
{
    public const int MaxNameLength = 80;
    public const int MaxRemindDays = 365;
    public const int MaxCustomInterval = 999;
    public const decimal MaxAmount = 999_999_999m;

    public string Name { get; set; } = "";
    public decimal? Amount { get; set; }
    public DateOnly DueDate { get; set; }
    public Recurrence Recurrence { get; set; } = new();
    public int RemindDaysBefore { get; set; } = 3;
    public TimeOnly? RemindTime { get; set; }

    public static BillInput From(Bill bill) => new()
    {
        Name = bill.Name,
        Amount = bill.Amount,
        DueDate = bill.DueDate,
        Recurrence = bill.Recurrence.Clone(),
        RemindDaysBefore = bill.RemindDaysBefore,
        RemindTime = bill.RemindTime,
    };

    public List<string> Validate()
    {
        var errors = new List<string>();
        var name = Name?.Trim() ?? "";
        if (name.Length == 0) errors.Add("Please enter a bill name.");
        else if (name.Length > MaxNameLength) errors.Add($"The bill name can be at most {MaxNameLength} characters.");
        if (Amount is < 0 or > MaxAmount) errors.Add("The amount must be between 0 and 999,999,999.");
        if (DueDate.Year is < 2000 or > 2200) errors.Add("Please pick a due date.");
        if (RemindDaysBefore is < 0 or > MaxRemindDays) errors.Add($"Reminder days must be between 0 and {MaxRemindDays}.");
        if (Recurrence is null) errors.Add("Please choose how often the bill repeats.");
        else if (Recurrence.Kind == RecurrenceKind.Custom && Recurrence.Interval is < 1 or > MaxCustomInterval)
            errors.Add($"The custom repeat must be between 1 and {MaxCustomInterval}.");
        return errors;
    }

    public void EnsureValid()
    {
        var errors = Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));
    }
}

/// <summary>
/// The single place bills are changed. Every change is saved to disk immediately.
/// Not thread-safe: call it from one thread (the UI thread).
/// </summary>
public sealed class BillService
{
    private readonly IDataStore _store;
    private readonly IClock _clock;

    public BillService(IDataStore store, IClock clock, AppData data)
    {
        _store = store;
        _clock = clock;
        Data = data;
        Data.Normalize();
    }

    public AppData Data { get; }
    public AppSettings Settings => Data.Settings;
    public IReadOnlyList<Bill> Bills => Data.Bills;
    public DateTime Now => _clock.Now;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now);

    /// <summary>Raised after any change to bills or settings.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when writing to disk fails. The change is still held in memory.</summary>
    public event EventHandler<Exception>? SaveFailed;

    public Bill? Find(Guid id) => Data.Bills.FirstOrDefault(b => b.Id == id);

    public BillStatus StatusOf(Bill bill) => BillSchedule.StatusOf(bill, Settings, Now);

    public Bill AddBill(BillInput input)
    {
        input.EnsureValid();
        var bill = new Bill
        {
            Name = input.Name.Trim(),
            Amount = RoundAmount(input.Amount),
            DueDate = input.DueDate,
            AnchorDate = input.DueDate,
            Recurrence = input.Recurrence.Clone(),
            RemindDaysBefore = input.RemindDaysBefore,
            RemindTime = input.RemindTime,
            CreatedAt = Now,
        };
        Data.Bills.Add(bill);
        Commit();
        return bill;
    }

    public void UpdateBill(Guid id, BillInput input)
    {
        input.EnsureValid();
        var bill = Get(id);

        bool dateChanged = bill.DueDate != input.DueDate;
        bool recurrenceChanged = !bill.Recurrence.SameAs(input.Recurrence);
        bool reminderChanged = dateChanged || recurrenceChanged
            || bill.RemindDaysBefore != input.RemindDaysBefore
            || bill.RemindTime != input.RemindTime;

        bill.Name = input.Name.Trim();
        bill.Amount = RoundAmount(input.Amount);
        bill.DueDate = input.DueDate;
        bill.Recurrence = input.Recurrence.Clone();
        bill.RemindDaysBefore = input.RemindDaysBefore;
        bill.RemindTime = input.RemindTime;

        // Re-anchor only when the schedule itself changed, so a bill due on the 31st keeps its anchor.
        if (dateChanged || recurrenceChanged) bill.AnchorDate = bill.DueDate;

        if (bill.IsCompleted)
        {
            if (dateChanged)
            {
                bill.IsCompleted = false; // moved to a new date: it's a new, unpaid bill
            }
            else if (recurrenceChanged && bill.Recurrence.IsRecurring)
            {
                // A paid one-time bill turned into a repeating one: it continues from its next date.
                bill.IsCompleted = false;
                bill.DueDate = bill.Recurrence.NextAfter(bill.AnchorDate, bill.DueDate) ?? bill.DueDate;
                bill.AnchorDate = bill.DueDate;
            }
        }

        // The reminder moment moved, so the bill should be announced afresh when it arrives.
        if (reminderChanged) bill.Reminder = new ReminderState();

        Commit();
    }

    public void DeleteBill(Guid id)
    {
        Data.Bills.Remove(Get(id));
        Commit();
    }

    /// <summary>
    /// Records a payment for the current due date. A repeating bill moves to its next due date;
    /// a one-time bill is marked done.
    /// </summary>
    public Payment MarkPaid(Guid id, DateOnly paidOn, decimal? amountPaid)
    {
        var bill = Get(id);
        if (bill.IsCompleted) throw new InvalidOperationException($"\"{bill.Name}\" is already marked paid.");
        if (amountPaid is < 0 or > BillInput.MaxAmount) throw new ArgumentException("The amount paid must be between 0 and 999,999,999.");

        var payment = new Payment
        {
            DueDate = bill.DueDate,
            PaidOn = paidOn,
            AmountPaid = RoundAmount(amountPaid),
            RecordedAt = Now,
            PriorReminder = bill.Reminder.Clone(),
        };
        bill.Payments.Add(payment);

        var next = bill.Recurrence.NextAfter(bill.AnchorDate, bill.DueDate);
        if (next is null) bill.IsCompleted = true;
        else bill.DueDate = next.Value;

        bill.Reminder = new ReminderState();
        Commit();
        return payment;
    }

    /// <summary>
    /// Sets what's owed for the bill's current due date (say, this month's credit card statement). It's used
    /// instead of the usual amount until that date is paid. Null removes it. Returns false if nothing changed.
    /// </summary>
    public bool SetAmountDue(Guid id, decimal? amount)
    {
        var bill = Get(id);
        if (bill.IsCompleted) throw new InvalidOperationException($"\"{bill.Name}\" is already marked paid.");
        if (amount is < 0 or > BillInput.MaxAmount) throw new ArgumentException("The amount due must be between 0 and 999,999,999.");

        amount = RoundAmount(amount);
        if (amount == bill.AmountDueNow) return false;

        bill.AmountDue = amount;
        bill.AmountDueFor = amount is null ? null : bill.DueDate;
        Commit();
        return true;
    }

    /// <summary>Removes the most recent payment and puts the bill back on that due date.</summary>
    public bool UndoLastPayment(Guid id)
    {
        var bill = Get(id);
        var last = bill.LastPayment;
        if (last is null) return false;

        bill.Payments.RemoveAt(bill.Payments.Count - 1);
        bill.DueDate = last.DueDate;
        bill.IsCompleted = false;
        if (bill.AnchorDate > bill.DueDate) bill.AnchorDate = bill.DueDate;
        bill.Reminder = last.PriorReminder?.Clone() ?? new ReminderState();
        Commit();
        return true;
    }

    /// <summary>Hides a bill the user no longer pays: no reminders, and it leaves Due now and the calendar.</summary>
    public void HideBill(Guid id)
    {
        var bill = Get(id);
        if (bill.IsHidden) return;
        bill.IsHidden = true;
        bill.HiddenOn = Today;
        Commit();
    }

    /// <summary>True if the bill is hidden, repeats, and its due date passed while it was hidden.</summary>
    public bool MissedDueDateWhileHidden(Bill bill) =>
        bill.IsHidden && !bill.IsCompleted && bill.Recurrence.IsRecurring && bill.DueDate < Today;

    /// <summary>The first due date from today on, for a repeating bill whose due date has passed.</summary>
    public DateOnly NextDueDateFromToday(Bill bill) =>
        bill.DueDate >= Today ? bill.DueDate : bill.Recurrence.NextAfter(bill.AnchorDate, Today.AddDays(-1)) ?? bill.DueDate;

    /// <summary>
    /// Brings a hidden bill back. With <paramref name="skipMissedDueDates"/>, a repeating bill whose due date
    /// passed while hidden moves to its next due date from today (the missed ones are not recorded as paid).
    /// </summary>
    public void UnhideBill(Guid id, bool skipMissedDueDates)
    {
        var bill = Get(id);
        if (!bill.IsHidden) return;
        bill.IsHidden = false;
        bill.HiddenOn = null;

        if (skipMissedDueDates && !bill.IsCompleted && bill.Recurrence.IsRecurring && bill.DueDate < Today)
        {
            bill.DueDate = NextDueDateFromToday(bill);
            bill.Reminder = new ReminderState();
        }
        Commit();
    }

    /// <summary>Checks the clock and returns any reminders that should be shown now.</summary>
    public List<ReminderNotice> CheckReminders()
    {
        var notices = ReminderEngine.Evaluate(Data.Bills, Settings, Now);
        if (notices.Count > 0) Save();
        return notices;
    }

    public GlowLevel GlowLevel => ReminderEngine.GlowLevelOf(Data.Bills, Settings, Now);

    public List<Bill> GlowingBills()
    {
        var now = Now;
        return Data.Bills.Where(b => ReminderEngine.IsGlowing(b, Settings, now)).ToList();
    }

    public int DismissGlow()
    {
        int count = ReminderEngine.DismissGlow(Data.Bills, Settings, Now);
        if (count > 0) Commit();
        return count;
    }

    /// <summary>How many days ahead the desktop widget's "Next" list looks.</summary>
    public const int ComingUpDays = 30;

    /// <summary>
    /// Unpaid bills that aren't due yet (their reminder hasn't started) but are due within the next
    /// <paramref name="days"/> days, soonest first. Each bill appears once, with its next due date.
    /// </summary>
    public List<Bill> ComingUpBills(int days = ComingUpDays)
    {
        var now = Now;
        var until = DateOnly.FromDateTime(now).AddDays(days);
        return Data.Bills
            .Where(b => !b.IsCompleted && !b.IsHidden && b.DueDate <= until
                        && !BillSchedule.IsDueNow(BillSchedule.StatusOf(b, Settings, now)))
            .OrderBy(b => b.DueDate)
            .ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Unpaid bills whose reminder has started or that are due/overdue, soonest first.</summary>
    public List<Bill> DueNowBills()
    {
        var now = Now;
        return Data.Bills
            .Where(b => BillSchedule.IsDueNow(BillSchedule.StatusOf(b, Settings, now)))
            .OrderBy(b => b.DueDate)
            .ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public List<CalendarEntry> CalendarEntries(DateOnly from, DateOnly through) =>
        BillCalendar.GetEntries(Data.Bills, Settings, Now, from, through);

    public void UpdateSettings(Action<AppSettings> change)
    {
        change(Settings);
        Data.Normalize();
        Commit();
    }

    /// <summary>
    /// Replaces all bills, payment history and preferences with restored ones (from an export or a backup).
    /// Things that belong to this PC are kept: window and widget positions, the backup schedule, and update and
    /// tip bookkeeping.
    /// </summary>
    public void ReplaceData(AppData restored)
    {
        restored.Normalize();
        var mine = Settings;
        var s = restored.Settings;

        s.Window = mine.Window;
        s.LeftPaneWidth = mine.LeftPaneWidth;
        s.WidgetLeft = mine.WidgetLeft;
        s.WidgetTop = mine.WidgetTop;
        s.LastUpdateCheck = mine.LastUpdateCheck;
        s.SkipVersion = mine.SkipVersion;
        s.UpdateInstalling = mine.UpdateInstalling;
        s.UpdateInstallerPid = mine.UpdateInstallerPid;
        s.UpdateFailed = mine.UpdateFailed;
        s.UpdateFailedAt = mine.UpdateFailedAt;
        s.TrayTipDismissed = mine.TrayTipDismissed;
        s.TrayRunningTipShown = mine.TrayRunningTipShown;
        s.ScheduledBackupEnabled = mine.ScheduledBackupEnabled;
        s.BackupFolder = mine.BackupFolder;
        s.BackupTime = mine.BackupTime;
        s.BackupsToKeep = mine.BackupsToKeep;
        s.LastBackupAt = mine.LastBackupAt;
        s.LastBackupError = mine.LastBackupError;
        s.LastBackupAttemptAt = mine.LastBackupAttemptAt;

        Data.Version = AppData.CurrentVersion;
        Data.Bills = restored.Bills;
        Data.Settings = s;
        Data.Normalize();
        Commit();
    }

    /// <summary>Saves without raising <see cref="Changed"/> (for things like window position).</summary>
    public bool Save()
    {
        try
        {
            _store.Save(Data);
            return true;
        }
        catch (Exception ex)
        {
            SaveFailed?.Invoke(this, ex);
            return false;
        }
    }

    private void Commit()
    {
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private Bill Get(Guid id) =>
        Find(id) ?? throw new KeyNotFoundException("That bill no longer exists.");

    private static decimal? RoundAmount(decimal? amount) =>
        amount is null ? null : Math.Round(amount.Value, 2, MidpointRounding.AwayFromZero);
}

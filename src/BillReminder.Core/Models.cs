using System.Text.Json.Serialization;

namespace BillReminder.Core;

/// <summary>A bill the user wants to be reminded about.</summary>
public sealed class Bill
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    /// <summary>Expected amount, if the user entered one.</summary>
    public decimal? Amount { get; set; }

    /// <summary>
    /// What's owed this time (say, this month's credit card statement), entered from the desktop widget.
    /// It counts only for the due date in <see cref="AmountDueFor"/>: once that date is paid it stops
    /// applying, and if the payment is undone it applies again.
    /// </summary>
    public decimal? AmountDue { get; set; }

    /// <summary>The due date <see cref="AmountDue"/> was entered for.</summary>
    public DateOnly? AmountDueFor { get; set; }

    /// <summary>The current due date: the oldest occurrence that has not been paid yet.</summary>
    public DateOnly DueDate { get; set; }

    /// <summary>
    /// The date the repeating schedule is measured from. Occurrences are always computed as
    /// anchor + n × interval, so a bill due on the 31st returns to the 31st after a short month
    /// instead of drifting to the 28th.
    /// </summary>
    public DateOnly AnchorDate { get; set; }

    public Recurrence Recurrence { get; set; } = new();

    /// <summary>How many days before the due date the reminder starts.</summary>
    public int RemindDaysBefore { get; set; } = 3;

    /// <summary>Time of day for the reminder. Null means "use the default reminder time".</summary>
    public TimeOnly? RemindTime { get; set; }

    /// <summary>True once a one-time bill has been paid.</summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    /// A bill the user no longer pays. It keeps its history but gets no reminders and is left out of
    /// "Due now", the calendar, and (unless asked for) the Upcoming list.
    /// </summary>
    public bool IsHidden { get; set; }

    public DateOnly? HiddenOn { get; set; }

    /// <summary>Payment history, oldest first.</summary>
    public List<Payment> Payments { get; set; } = [];

    /// <summary>Bookkeeping that makes sure each reminder is shown, and shown only as often as intended.</summary>
    public ReminderState Reminder { get; set; } = new();

    public DateTime CreatedAt { get; set; }

    [JsonIgnore]
    public Payment? LastPayment => Payments.Count == 0 ? null : Payments[^1];

    /// <summary>The amount due entered for the current due date, if there is one.</summary>
    [JsonIgnore]
    public decimal? AmountDueNow => !IsCompleted && AmountDueFor == DueDate ? AmountDue : null;

    /// <summary>What to pay this time: the amount due entered for this due date, otherwise the usual amount.</summary>
    [JsonIgnore]
    public decimal? AmountToPay => AmountDueNow ?? Amount;
}

public sealed class Payment
{
    /// <summary>The due date (occurrence) this payment covered.</summary>
    public DateOnly DueDate { get; set; }

    /// <summary>The day the user says they paid.</summary>
    public DateOnly PaidOn { get; set; }

    public decimal? AmountPaid { get; set; }

    /// <summary>When the payment was recorded in the app.</summary>
    public DateTime RecordedAt { get; set; }

    /// <summary>
    /// Reminder bookkeeping from before this payment, so undoing a payment
    /// doesn't re-announce a reminder the user already saw.
    /// </summary>
    public ReminderState? PriorReminder { get; set; }
}

public sealed class ReminderState
{
    /// <summary>The due date the first reminder notice was shown for.</summary>
    public DateOnly? NotifiedForDue { get; set; }

    /// <summary>The calendar day the most recent notice was shown.</summary>
    public DateOnly? LastNotifiedOn { get; set; }

    /// <summary>The exact time the most recent notice was shown.</summary>
    public DateTime? LastNotifiedAt { get; set; }

    /// <summary>The due date the tray glow was dismissed for.</summary>
    public DateOnly? GlowDismissedForDue { get; set; }

    /// <summary>When the tray glow was dismissed. The glow returns with the next notice.</summary>
    public DateTime? GlowDismissedAt { get; set; }

    public ReminderState Clone() => (ReminderState)MemberwiseClone();
}

public enum UpcomingSort
{
    DueDate,
    DatePaid,
    Name,
}

public enum WidgetSize
{
    Small,
    Medium,
    Large,
    ExtraLarge,
}

public enum AppTheme
{
    Light,
    LightGrey,
    MediumGrey,
    DarkGrey,
    Dark,
    BlackGold,
}

/// <summary>The little celebration that plays when a bill is marked paid.</summary>
public enum PaidAnimation
{
    Confetti,
    Fireworks,
    CoinShower,
    PaidStamp,
    Balloons,
    CheckMark,
    /// <summary>A different one each time.</summary>
    Surprise,
}

/// <summary>How fast the paid animation plays.</summary>
public enum AnimationSpeed
{
    Normal,
    Fast,
    Faster,
}

/// <summary>Where the paid animation plays.</summary>
public enum AnimationPlace
{
    /// <summary>Over the whole screen.</summary>
    FullScreen,
    /// <summary>Only inside the window the bill was paid from: the main window, the widget or the reminder pop-up.</summary>
    InsideWindow,
}

public static class AnimationSpeeds
{
    /// <summary>How many times faster than normal the animation (and its sound) runs.</summary>
    public static double Factor(this AnimationSpeed speed) => speed switch
    {
        AnimationSpeed.Fast => 1.5,
        AnimationSpeed.Faster => 2.0,
        _ => 1.0,
    };
}

public sealed class WindowBounds
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

public sealed class AppSettings
{
    public TimeOnly DefaultRemindTime { get; set; } = new(9, 0);
    public int DefaultRemindDaysBefore { get; set; } = 3;
    public bool RepeatDailyUntilPaid { get; set; } = true;
    public bool ShowReminderPopup { get; set; } = true;

    /// <summary>Pulse the tray icon while bills are due. Off: it stays still, in the color that says so.</summary>
    public bool FlashTrayIcon { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public UpcomingSort UpcomingSort { get; set; } = UpcomingSort.DueDate;

    /// <summary>Flips the natural order (soonest due / most recently paid / A–Z first).</summary>
    public bool UpcomingSortReversed { get; set; }

    public bool ShowPaidBills { get; set; }
    public bool ShowHiddenBills { get; set; }
    public AppTheme Theme { get; set; } = AppTheme.Light;

    public const double DefaultLeftPaneWidth = 370;
    public double LeftPaneWidth { get; set; } = DefaultLeftPaneWidth;

    /// <summary>Show the small "Bills due" widget on the desktop.</summary>
    public bool ShowDesktopWidget { get; set; } = true;

    /// <summary>Keep the widget above other windows (otherwise it sits on the desktop, behind apps).</summary>
    public bool WidgetOnTop { get; set; }

    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public WidgetSize WidgetSize { get; set; } = WidgetSize.Medium;

    /// <summary>Show the small month calendar under the widget's bill list.</summary>
    public bool WidgetShowCalendar { get; set; }

    public const int MaxWidgetNextRows = 30;
    public const int DefaultWidgetNextRows = 2;

    /// <summary>
    /// How many bills the widget's "Next 30 days" list shows at once (the rest scroll); 0 hides the list.
    /// Set by dragging the bar under the list.
    /// </summary>
    public int WidgetNextRows { get; set; } = DefaultWidgetNextRows;

    /// <summary>Play a short animation every time a bill is marked paid.</summary>
    public bool PlayPaidAnimation { get; set; }
    public PaidAnimation PaidAnimation { get; set; } = PaidAnimation.Confetti;
    public AnimationSpeed PaidAnimationSpeed { get; set; } = AnimationSpeed.Normal;
    public AnimationPlace PaidAnimationPlace { get; set; } = AnimationPlace.FullScreen;

    /// <summary>Play the animation's sound along with it.</summary>
    public bool PlayPaidSound { get; set; }

    /// <summary>Save a copy of all data to <see cref="BackupFolder"/> every day at <see cref="BackupTime"/>.</summary>
    public bool ScheduledBackupEnabled { get; set; }
    public string? BackupFolder { get; set; }
    public TimeOnly BackupTime { get; set; } = new(20, 0);

    public const int DefaultBackupsToKeep = 30;
    public const int MaxBackupsToKeep = 365;

    /// <summary>Only the newest this many of the app's own backup files are kept in the folder.</summary>
    public int BackupsToKeep { get; set; } = DefaultBackupsToKeep;

    /// <summary>When the last backup was saved successfully.</summary>
    public DateTime? LastBackupAt { get; set; }

    /// <summary>Why the most recent backup attempt failed, or null if it worked.</summary>
    public string? LastBackupError { get; set; }
    public DateTime? LastBackupAttemptAt { get; set; }

    /// <summary>Look for a newer release on GitHub about once a day.</summary>
    public bool AutoCheckForUpdates { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }

    /// <summary>
    /// A new version found by the daily check is downloaded, checked and put in with nothing shown, when the PC has been
    /// left alone and nothing of the app is open, or when the app is exited. Off: it's only announced.
    /// </summary>
    public bool InstallUpdatesAutomatically { get; set; } = true;

    /// <summary>A version the user chose to skip ("1.7.0"): no reminders about it, and it's never installed by itself.</summary>
    public string? SkipVersion { get; set; }

    /// <summary>The version an update's installer was started for, and its process ID: the next start tells whether it went in.</summary>
    public string? UpdateInstalling { get; set; }
    public int UpdateInstallerPid { get; set; }

    /// <summary>A version that didn't go in, and when: said once, and tried again by itself a day later.</summary>
    public string? UpdateFailed { get; set; }
    public DateTime? UpdateFailedAt { get; set; }

    public bool TrayTipDismissed { get; set; }
    public bool TrayRunningTipShown { get; set; }
    public WindowBounds? Window { get; set; }
}

/// <summary>Everything the app stores on disk.</summary>
public sealed class AppData
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public List<Bill> Bills { get; set; } = [];
    public AppSettings Settings { get; set; } = new();

    /// <summary>Repairs missing or out-of-range values so a hand-edited or older file can't break the app.</summary>
    public void Normalize()
    {
        Bills ??= [];
        Settings ??= new AppSettings();
        Bills.RemoveAll(b => b is null);

        var seen = new HashSet<Guid>();
        foreach (var bill in Bills)
        {
            if (bill.Id == Guid.Empty || !seen.Add(bill.Id))
            {
                bill.Id = Guid.NewGuid();
                seen.Add(bill.Id);
            }

            bill.Name = string.IsNullOrWhiteSpace(bill.Name) ? "Untitled bill" : bill.Name.Trim();
            bill.Recurrence ??= Recurrence.Of(RecurrenceKind.OneTime);
            if (bill.Recurrence.Interval < 1) bill.Recurrence.Interval = 1;
            bill.Payments ??= [];
            bill.Payments.RemoveAll(p => p is null);
            bill.Reminder ??= new ReminderState();
            bill.RemindDaysBefore = Math.Clamp(bill.RemindDaysBefore, 0, BillInput.MaxRemindDays);
            if (bill.AnchorDate == default || bill.AnchorDate > bill.DueDate) bill.AnchorDate = bill.DueDate;
            if (bill.Amount < 0) bill.Amount = null;
            if (bill.AmountDue is null or < 0 or > BillInput.MaxAmount || bill.AmountDueFor is null)
            {
                bill.AmountDue = null;
                bill.AmountDueFor = null;
            }
        }

        Settings.DefaultRemindDaysBefore = Math.Clamp(Settings.DefaultRemindDaysBefore, 0, BillInput.MaxRemindDays);
        if (!Enum.IsDefined(Settings.UpcomingSort)) Settings.UpcomingSort = UpcomingSort.DueDate;
        if (!Enum.IsDefined(Settings.Theme)) Settings.Theme = AppTheme.Light;
        if (!Enum.IsDefined(Settings.WidgetSize)) Settings.WidgetSize = WidgetSize.Medium;
        if (!Enum.IsDefined(Settings.PaidAnimation)) Settings.PaidAnimation = PaidAnimation.Confetti;
        if (!Enum.IsDefined(Settings.PaidAnimationSpeed)) Settings.PaidAnimationSpeed = AnimationSpeed.Normal;
        if (!Enum.IsDefined(Settings.PaidAnimationPlace)) Settings.PaidAnimationPlace = AnimationPlace.FullScreen;
        Settings.BackupsToKeep = Math.Clamp(Settings.BackupsToKeep, 1, AppSettings.MaxBackupsToKeep);
        Settings.WidgetNextRows = Math.Clamp(Settings.WidgetNextRows, 0, AppSettings.MaxWidgetNextRows);
        if (string.IsNullOrWhiteSpace(Settings.BackupFolder)) Settings.BackupFolder = null;
        else Settings.BackupFolder = Settings.BackupFolder.Trim();
        if (double.IsNaN(Settings.LeftPaneWidth) || Settings.LeftPaneWidth is < 200 or > 1500)
            Settings.LeftPaneWidth = AppSettings.DefaultLeftPaneWidth;
        if (Settings.WidgetLeft is { } left && !double.IsFinite(left)) Settings.WidgetLeft = null;
        if (Settings.WidgetTop is { } top && !double.IsFinite(top)) Settings.WidgetTop = null;
    }
}

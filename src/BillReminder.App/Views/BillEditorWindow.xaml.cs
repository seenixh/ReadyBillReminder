using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BillReminder.Core;

namespace BillReminder.App.Views;

public partial class BillEditorWindow : Window
{
    private static readonly (string Label, RecurrenceKind Kind)[] Kinds =
    [
        ("One time", RecurrenceKind.OneTime),
        ("Weekly", RecurrenceKind.Weekly),
        ("Bi-weekly (every 2 weeks)", RecurrenceKind.BiWeekly),
        ("Monthly", RecurrenceKind.Monthly),
        ("Every 2 months", RecurrenceKind.EveryTwoMonths),
        ("Yearly", RecurrenceKind.Yearly),
        ("Custom…", RecurrenceKind.Custom),
    ];

    private static readonly (string Label, RecurrenceUnit Unit)[] Units =
    [
        ("days", RecurrenceUnit.Days),
        ("weeks", RecurrenceUnit.Weeks),
        ("months", RecurrenceUnit.Months),
        ("years", RecurrenceUnit.Years),
    ];

    private readonly BillService _service;
    private readonly Bill? _bill;
    private bool _syncing;

    internal BillEditorWindow(BillService service, Bill? bill, DateOnly? presetDueDate)
    {
        _service = service;
        _bill = bill;
        InitializeComponent();

        foreach (var kind in Kinds) RecurrenceBox.Items.Add(kind.Label);
        foreach (var unit in Units) UnitBox.Items.Add(unit.Label);
        for (int minutes = 0; minutes < 24 * 60; minutes += 30)
            TimeBox.Items.Add(BillText.Time(new TimeOnly(minutes / 60, minutes % 60)));

        var settings = service.Settings;
        var input = bill is null
            ? new BillInput
            {
                DueDate = presetDueDate ?? service.Today,
                Recurrence = Recurrence.Of(RecurrenceKind.Monthly),
                RemindDaysBefore = settings.DefaultRemindDaysBefore,
            }
            : BillInput.From(bill);

        Title = bill is null ? "Add bill" : "Edit bill";
        HeaderText.Text = bill is null ? "Add a bill" : "Edit bill";
        SaveButton.Content = bill is null ? "Add bill" : "Save changes";
        DeleteButton.Visibility = bill is null ? Visibility.Collapsed : Visibility.Visible;
        HideButton.Visibility = bill is null ? Visibility.Collapsed : Visibility.Visible;
        HideButton.Content = bill is { IsHidden: true } ? "Unhide" : "Hide";
        if (bill is { IsHidden: true })
        {
            PaidNote.Text = "This bill is hidden, so it won't remind you. Click “Unhide” to bring it back.";
            PaidNote.Visibility = Visibility.Visible;
        }
        else if (bill is { IsCompleted: true })
        {
            PaidNote.Text = "This one-time bill has been paid. Changing its due date makes it due again.";
            PaidNote.Visibility = Visibility.Visible;
        }

        bool isCustom = input.Recurrence.Kind == RecurrenceKind.Custom;
        NameBox.Text = input.Name;
        AmountBox.Text = BillText.AmountForEditing(input.Amount);
        DueField.Date = input.DueDate;
        RecurrenceBox.SelectedIndex = Array.FindIndex(Kinds, k => k.Kind == input.Recurrence.Kind);
        IntervalBox.Value = isCustom ? input.Recurrence.Interval : 3;
        UnitBox.SelectedIndex = isCustom ? Array.FindIndex(Units, u => u.Unit == input.Recurrence.Unit) : 2;
        DaysBox.Value = input.RemindDaysBefore;
        ReminderDateField.Date = input.DueDate.AddDays(-input.RemindDaysBefore);
        TimeCheck.IsChecked = input.RemindTime is not null;
        TimeBox.IsEnabled = input.RemindTime is not null;
        TimeBox.Text = BillText.Time(input.RemindTime ?? settings.DefaultRemindTime);
        TimeHint.Text = $"Otherwise you'll be reminded at your default time, {BillText.Time(settings.DefaultRemindTime)}.";

        DueField.DateChanged += (_, _) => { SyncReminderDate(); UpdateSummary(); };
        DaysBox.ValueChanged += (_, _) => { SyncReminderDate(); UpdateSummary(); };
        ReminderDateField.DateChanged += (_, _) => OnReminderDatePicked();
        RecurrenceBox.SelectionChanged += (_, _) => UpdateSummary();
        IntervalBox.ValueChanged += (_, _) => UpdateSummary();
        UnitBox.SelectionChanged += (_, _) => UpdateSummary();
        TimeCheck.Checked += (_, _) => OnTimeCheckChanged();
        TimeCheck.Unchecked += (_, _) => OnTimeCheckChanged();
        TimeBox.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateSummary);
        TimeBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateSummary()));
        NameBox.TextChanged += (_, _) => HideError();
        AmountBox.TextChanged += (_, _) => HideError();

        UpdateSummary();
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private RecurrenceKind SelectedKind => RecurrenceBox.SelectedIndex >= 0 ? Kinds[RecurrenceBox.SelectedIndex].Kind : RecurrenceKind.Monthly;

    private Recurrence BuildRecurrence() => SelectedKind == RecurrenceKind.Custom
        ? Recurrence.Custom(IntervalBox.Value, Units[Math.Max(0, UnitBox.SelectedIndex)].Unit)
        : Recurrence.Of(SelectedKind);

    /// <summary>"Days before" changed or the due date moved: move the reminder date to match.</summary>
    private void SyncReminderDate()
    {
        if (_syncing) return;
        _syncing = true;
        ReminderDateField.Date = DueField.Date.AddDays(-DaysBox.Value);
        _syncing = false;
    }

    /// <summary>The user picked a reminder date: work out "days before" from it.</summary>
    private void OnReminderDatePicked()
    {
        if (_syncing) return;
        _syncing = true;
        int days = DueField.Date.DayNumber - ReminderDateField.Date.DayNumber;
        if (days < 0)
        {
            days = 0;
            ReminderDateField.Date = DueField.Date;
        }
        else if (days > BillInput.MaxRemindDays)
        {
            days = BillInput.MaxRemindDays;
            ReminderDateField.Date = DueField.Date.AddDays(-days);
        }
        DaysBox.Value = days;
        _syncing = false;
        UpdateSummary();
    }

    private void OnTimeCheckChanged()
    {
        TimeBox.IsEnabled = TimeCheck.IsChecked == true;
        if (TimeBox.IsEnabled) TimeBox.Focus();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (!IsInitialized) return;

        var kind = SelectedKind;
        CustomPanel.Visibility = kind == RecurrenceKind.Custom ? Visibility.Visible : Visibility.Collapsed;

        int days = DaysBox.Value;
        DaysLabel.Text = days switch
        {
            0 => "days before (on the due date)",
            1 => "day before the due date",
            _ => "days before the due date",
        };

        TimeOnly? time = TimeCheck.IsChecked == true
            ? BillText.TryParseTime(TimeBox.Text, out var typed) ? typed : null
            : _service.Settings.DefaultRemindTime;

        var today = _service.Today;
        var due = DueField.Date;
        var reminderDate = due.AddDays(-days);

        if (time is null)
        {
            SummaryText.Text = "Type a reminder time, like 9:00 AM or 6:30 PM.";
        }
        else
        {
            SummaryText.Text = $"You'll be reminded on {BillText.LongDate(reminderDate)} at {BillText.Time(time.Value)}.";
            if (reminderDate.ToDateTime(time.Value) <= _service.Now && _bill is not { IsCompleted: true })
            {
                SummaryText.Text += due < today
                    ? " This due date has already passed, so it will show as overdue."
                    : " That time has already passed, so the reminder will start right away.";
            }
        }

        var recurrence = BuildRecurrence();
        if (recurrence.IsRecurring)
        {
            // Keep the original anchor when the schedule is unchanged (so e.g. the 31st stays the 31st).
            var anchor = _bill is not null && _bill.DueDate == due && _bill.Recurrence.SameAs(recurrence) ? _bill.AnchorDate : due;
            var following = recurrence.Occurrences(anchor, due, DateOnly.MaxValue).Skip(1).Take(3).Select(d => BillText.ShortDate(d, today));
            ScheduleText.Text = $"{recurrence.Describe()}. After that it's due {string.Join(", ", following)}, and so on.";
        }
        else
        {
            ScheduleText.Text = "One-time bill.";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        HideError();

        if (!BillText.TryParseAmount(AmountBox.Text, out var amount))
        {
            ShowError("Please enter the amount as a number, like 45.99 — or leave it blank.");
            AmountBox.Focus();
            return;
        }

        TimeOnly? time = null;
        if (TimeCheck.IsChecked == true)
        {
            if (!BillText.TryParseTime(TimeBox.Text, out var parsed))
            {
                ShowError("Please enter a reminder time like 9:00 AM, or untick “At a set time”.");
                TimeBox.Focus();
                return;
            }
            time = parsed;
        }

        var input = new BillInput
        {
            Name = NameBox.Text,
            Amount = amount,
            DueDate = DueField.Date,
            Recurrence = BuildRecurrence(),
            RemindDaysBefore = DaysBox.Value,
            RemindTime = time,
        };

        var errors = input.Validate();
        if (errors.Count > 0)
        {
            ShowError(string.Join("\n", errors));
            if (string.IsNullOrWhiteSpace(NameBox.Text)) NameBox.Focus();
            return;
        }

        try
        {
            if (_bill is null) _service.AddBill(input);
            else _service.UpdateBill(_bill.Id, input);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            ShowError(ex.Message);
            return;
        }

        DialogResult = true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_bill is null) return;
        var message = $"Delete “{_bill.Name}”?\n\nIts reminders and payment history will be removed. This can't be undone.";
        if (!BillActions.Confirm(this, message, "Delete bill", MessageBoxImage.Warning)) return;

        try
        {
            _service.DeleteBill(_bill.Id);
        }
        catch (KeyNotFoundException)
        {
            // Already gone.
        }
        DialogResult = true;
    }

    /// <summary>Hides (or unhides) the bill right away and closes the editor without saving other changes.</summary>
    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (_bill is null) return;
        if (_bill.IsHidden) BillActions.UnhideBill(this, _bill);
        else BillActions.HideBill(this, _bill);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        if (ErrorText is null) return;
        ErrorText.Visibility = Visibility.Collapsed;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BillReminder.App.Celebrations;
using BillReminder.App.Services;
using BillReminder.App.Views;
using BillReminder.Core;

namespace BillReminder.App;

/// <summary>The user-facing actions (add, edit, mark paid, undo, delete) shared by every window and the tray.</summary>
internal static class BillActions
{
    private static Window? _openDialog;

    public static bool IsDialogOpen => _openDialog is not null;

    /// <summary>Raised after any dialog from here closes.</summary>
    public static event Action? DialogClosed;

    private static BillService Service => App.Instance.Service;

    public static void AddBill(Window? owner, DateOnly? dueDate = null) =>
        ShowDialog(() => new BillEditorWindow(Service, null, dueDate), owner);

    public static void EditBill(Window? owner, Bill bill)
    {
        if (Exists(owner, bill)) ShowDialog(() => new BillEditorWindow(Service, bill, null), owner);
    }

    /// <summary>Raised after an action that can be undone with one click (message, undo).</summary>
    public static event Action<string, Action>? UndoableActionDone;

    /// <summary>
    /// Asks for the payment details and records it. <paramref name="paidFrom"/> is the window the Pay button was in
    /// when it isn't the <paramref name="owner"/> (the widget), so the animation can play inside it.
    /// </summary>
    public static void MarkPaid(Window? owner, Bill bill, Window? paidFrom = null)
    {
        if (!Exists(owner, bill) || bill.IsCompleted) return;

        // Remember where the dialog was, so the animation plays right where the bill was paid.
        Int32Rect? where = null;
        bool? result = ShowDialog(() =>
        {
            var dialog = new MarkPaidWindow(Service, bill);
            dialog.Closing += (_, _) => where = CelebrationPlayer.ScreenBoundsOf(dialog);
            return dialog;
        }, owner);
        if (result != true || bill.LastPayment is not { } payment) return;

        CelebrationPlayer.PlayForPayment(Service.Settings, where, $"{bill.Name} · {payment.PaidOn:MMM d, yyyy}", paidFrom, owner);

        var next = bill.IsCompleted ? "" : $" Next due {BillText.LongDate(bill.DueDate)}.";
        UndoableActionDone?.Invoke($"“{bill.Name}” marked paid.{next}", () =>
        {
            // Only undo if nothing else has been recorded for this bill since.
            if (Service.Find(bill.Id) is not null && ReferenceEquals(bill.LastPayment, payment))
                Service.UndoLastPayment(bill.Id);
        });
    }

    /// <summary>Hides a bill the user no longer pays. Nothing is lost; it can be unhidden any time.</summary>
    public static void HideBill(Window? owner, Bill bill)
    {
        if (!Exists(owner, bill) || bill.IsHidden) return;
        Try(owner, () => Service.HideBill(bill.Id));
        UndoableActionDone?.Invoke($"“{bill.Name}” is hidden and won't remind you. Tick “Show hidden bills” to see it again.", () =>
        {
            if (Service.Find(bill.Id) is { IsHidden: true }) Service.UnhideBill(bill.Id, skipMissedDueDates: false);
        });
    }

    public static void UnhideBill(Window? owner, Bill bill)
    {
        if (!Exists(owner, bill) || !bill.IsHidden) return;

        bool skip = false;
        if (Service.MissedDueDateWhileHidden(bill))
        {
            var next = Service.NextDueDateFromToday(bill);
            var today = Service.Today;
            var message =
                $"“{bill.Name}” was due on {BillText.LongDate(bill.DueDate)}, and that date has passed.\n\n" +
                $"Yes: move it to its next due date, {BillText.LongDate(next)} (missed dates are skipped, not marked paid).\n" +
                $"No: keep {BillText.ShortDate(bill.DueDate, today)}, so it shows as overdue.";
            var answer = owner is { IsVisible: true }
                ? MessageBox.Show(owner, message, "Unhide bill", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes)
                : MessageBox.Show(message, "Unhide bill", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Cancel) return;
            skip = answer == MessageBoxResult.Yes;
        }

        Try(owner, () => Service.UnhideBill(bill.Id, skip));
    }

    /// <summary>Opens Settings (on its Updates page with <paramref name="updates"/>; one already open goes to that page).</summary>
    public static void OpenSettings(Window? owner, bool updates = false)
    {
        if (updates && _openDialog is SettingsWindow open) open.ShowUpdatesPage();
        ShowDialog(() => new SettingsWindow(Service, updates), owner);
    }

    public static void UndoLastPayment(Window? owner, Bill bill)
    {
        if (!Exists(owner, bill) || bill.LastPayment is not { } last) return;

        var paid = last.AmountPaid is null ? "" : $" ({BillText.Amount(last.AmountPaid)})";
        var message =
            $"Undo the payment{paid} recorded for “{bill.Name}”?\n\n" +
            $"The bill will go back to being due on {BillText.LongDate(last.DueDate)}.";
        if (Confirm(owner, message, "Undo payment", MessageBoxImage.Question))
            Try(owner, () => Service.UndoLastPayment(bill.Id));
    }

    public static void DeleteBill(Window? owner, Bill bill)
    {
        if (!Exists(owner, bill)) return;
        var message = $"Delete “{bill.Name}”?\n\nIts reminders and payment history will be removed. This can't be undone." +
                      (bill.IsHidden ? "" : "\n\nTip: if you just don't pay this bill anymore, choose Hide instead to keep its history.");
        if (Confirm(owner, message, "Delete bill", MessageBoxImage.Warning))
            Try(owner, () => Service.DeleteBill(bill.Id));
    }

    // ----- Menus -----

    /// <summary>
    /// Menus inherit the font of whatever they're opened from, so always set a normal text font
    /// (opening from an icon button would otherwise show the symbol font).
    /// </summary>
    private static ContextMenu NewMenu() => new() { FontSize = 15, FontFamily = new FontFamily("Segoe UI") };

    public static ContextMenu BuildBillMenu(Window owner, Bill bill, CalendarEntry? entry = null)
    {
        var menu = NewMenu();
        menu.Items.Add(HeaderItem(bill.Name, Subtitle(bill, entry)));
        menu.Items.Add(new Separator());
        foreach (var item in ActionItems(owner, bill, entry)) menu.Items.Add(item);
        return menu;
    }

    public static ContextMenu BuildDayMenu(Window owner, DateOnly date, IReadOnlyList<CalendarEntry> entries)
    {
        var menu = NewMenu();
        menu.Items.Add(HeaderItem(BillText.LongDate(date), null));
        menu.Items.Add(new Separator());
        foreach (var entry in entries)
        {
            var prefix = entry.Kind == CalendarEntryKind.Paid ? "✓ " : "";
            var parent = new MenuItem { Header = $"{prefix}{entry.Bill.Name} — {Subtitle(entry.Bill, entry)}" };
            foreach (var item in ActionItems(owner, entry.Bill, entry)) parent.Items.Add(item);
            menu.Items.Add(parent);
        }
        if (entries.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("Add a bill due this day…", "", () => AddBill(owner, date)));
        return menu;
    }

    public static void Open(ContextMenu menu, UIElement target)
    {
        menu.PlacementTarget = target;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static IEnumerable<Control> ActionItems(Window owner, Bill bill, CalendarEntry? entry)
    {
        var kind = entry?.Kind ?? CalendarEntryKind.Current;
        var today = Service.Today;

        if (bill.IsHidden)
        {
            yield return Item("Unhide (start reminding again)", "", () => UnhideBill(owner, bill));
            yield return Item("Edit…", "", () => EditBill(owner, bill));
            yield return new Separator();
            yield return Item("Delete…", "", () => DeleteBill(owner, bill));
            yield break;
        }

        if (kind == CalendarEntryKind.Current && !bill.IsCompleted)
            yield return Item("Mark paid…", "", () => MarkPaid(owner, bill));

        var last = bill.LastPayment;
        bool canUndo = last is not null
            && (kind == CalendarEntryKind.Current || (kind == CalendarEntryKind.Paid && ReferenceEquals(entry!.Payment, last)));
        if (canUndo)
            yield return Item($"Undo paid status (due {BillText.ShortDate(last!.DueDate, today)})", "", () => UndoLastPayment(owner, bill));

        yield return Item("Edit…", "", () => EditBill(owner, bill));
        yield return Item("Hide (no longer paying it)", "", () => HideBill(owner, bill));
        yield return new Separator();
        yield return Item("Delete…", "", () => DeleteBill(owner, bill));
    }

    private static string Subtitle(Bill bill, CalendarEntry? entry)
    {
        var today = Service.Today;
        if (entry is { Kind: CalendarEntryKind.Paid, Payment: { } payment })
            return "paid " + BillText.ShortDate(payment.PaidOn, today) + (payment.AmountPaid is null ? "" : ", " + BillText.Amount(payment.AmountPaid));
        if (entry is { Kind: CalendarEntryKind.Projected })
            return "coming up " + BillText.ShortDate(entry.Date, today);
        if (bill.IsHidden) return "hidden" + (bill.HiddenOn is { } hidden ? " since " + BillText.ShortDate(hidden, today) : "");
        if (bill.IsCompleted) return "paid";
        var due = BillText.DueText(bill.DueDate, today);
        return char.ToLowerInvariant(due[0]) + due[1..];
    }

    private static MenuItem HeaderItem(string title, string? subtitle)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        if (subtitle is not null)
            panel.Children.Add(new TextBlock { Text = subtitle, FontSize = 13, Foreground = Palette.Get("TextSecondary") });
        return new MenuItem { Header = panel, IsHitTestVisible = false, Focusable = false };
    }

    private static MenuItem Item(string text, string glyph, Action action)
    {
        var item = new MenuItem
        {
            Header = text,
            Icon = new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        item.Click += (_, _) => action();
        return item;
    }

    // ----- Helpers -----

    private static bool? ShowDialog(Func<Window> create, Window? owner)
    {
        if (_openDialog is { } open)
        {
            open.Activate();
            return null;
        }

        Window dialog;
        try
        {
            dialog = create();
        }
        catch (Exception ex)
        {
            Log.Error("Opening a dialog failed", ex);
            ShowError(owner, "Sorry, that window couldn't be opened.\n\n" + ex.Message);
            return null;
        }

        if (owner is { IsVisible: true, WindowState: not WindowState.Minimized } and not ReminderPopup)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            // Opened from the tray or pop-up: make sure it comes to the front.
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;
            dialog.Topmost = true;
            dialog.ContentRendered += (_, _) =>
            {
                dialog.Activate();
                dialog.Topmost = false;
            };
        }

        _openDialog = dialog;
        try
        {
            return dialog.ShowDialog();
        }
        finally
        {
            _openDialog = null;
            DialogClosed?.Invoke();
        }
    }

    private static bool Exists(Window? owner, Bill bill)
    {
        if (Service.Find(bill.Id) is not null) return true;
        ShowError(owner, "That bill no longer exists.");
        return false;
    }

    private static void Try(Window? owner, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            ShowError(owner, ex.Message);
        }
    }

    public static bool Confirm(Window? owner, string message, string title, MessageBoxImage image)
    {
        var result = owner is { IsVisible: true }
            ? MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, image, MessageBoxResult.No)
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, image, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    public static void ShowError(Window? owner, string message)
    {
        if (owner is { IsVisible: true }) MessageBox.Show(owner, message, "Ready Bill Reminder", MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(message, "Ready Bill Reminder", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

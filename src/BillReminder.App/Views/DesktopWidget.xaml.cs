using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BillReminder.App.Services;
using BillReminder.Core;

namespace BillReminder.App.Views;

/// <summary>
/// A small card on the desktop listing the bills that are due. It sits behind your apps like part of the
/// desktop (or on top, if chosen), never takes focus from what you're doing, and stays out of the taskbar
/// and Alt+Tab. When you press Win+D / "Show desktop" it brings itself back into view.
/// </summary>
public partial class DesktopWidget : Window, Celebrations.ICelebrationHost
{
    FrameworkElement Celebrations.ICelebrationHost.CelebrationArea => Frame;

    double Celebrations.ICelebrationHost.CelebrationCornerRadius => Frame.CornerRadius.TopLeft * Scale.ScaleX;

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExAppWindow = 0x00040000;
    private const uint EventSystemForeground = 0x0003;
    private const uint WinEventOutOfContext = 0x0000;
    private const int SwShowNoActivate = 4;
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010, SwpShowWindow = 0x0040;

    private readonly BillService _service;
    private readonly DispatcherTimer _savePosition;
    private WinEventProc? _foregroundProc; // kept in a field so it isn't garbage-collected
    private IntPtr _foregroundHook;
    private IntPtr _handle;
    private string _signature = "";
    private DateOnly _calendarMonth;
    private DateOnly _lastToday;

    internal DesktopWidget(BillService service)
    {
        _service = service;
        InitializeComponent();
        DataContext = this;

        var today = service.Today;
        _lastToday = today;
        _calendarMonth = new DateOnly(today.Year, today.Month, 1);
        var format = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat;
        for (int i = 0; i < 7; i++) WeekdayLetters.Add(format.ShortestDayNames[((int)format.FirstDayOfWeek + i) % 7]);

        _savePosition = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _savePosition.Tick += (_, _) => SavePosition();

        ApplySize();
        PlaceOnScreen();
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => KeepOnScreen();
        LocationChanged += (_, _) =>
        {
            _savePosition.Stop();
            _savePosition.Start();
        };
        // Clicking away while typing an amount due keeps what was typed (or drops it if it isn't a number).
        Deactivated += (_, _) => EndAmountDue(save: true, giveBackFocus: false);
        Closed += (_, _) =>
        {
            if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        };

        Refresh(force: true);
    }

    // ----- "Next 30 days" list -----

    // Each bill in the list is one row this tall; the list shows a whole number of rows.
    private const double NextRowHeight = 18;

    private int _dragStartRows, _dragRows;
    private double _dragStartScreenY, _dragPixelsPerRow;

    /// <summary>One bill per notch of the mouse wheel (the list scrolls by whole bills).</summary>
    private void NextScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta < 0) NextScroller.LineDown();
        else if (e.Delta > 0) NextScroller.LineUp();
        e.Handled = true;
    }

    /// <summary>Shows this many bills at once (0 hides the list, leaving only the bar to drag it open again).</summary>
    private void ShowNextRows(int rows)
    {
        NextScroller.MaxHeight = rows * NextRowHeight;
        var shown = rows > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextHeader.Visibility = shown;
        NextScroller.Visibility = shown;
        NextGrip.ToolTip = rows > 0
            ? "Drag to show more or fewer bills. Drag all the way up to hide them."
            : $"Drag down to show the bills due in the next {BillService.ComingUpDays} days";
    }

    private int MostNextRows => Math.Clamp(NextList.Children.Count, 1, AppSettings.MaxWidgetNextRows);

    private double MouseScreenY() => PointToScreen(Mouse.GetPosition(this)).Y;

    // The size follows how far the mouse has moved since the drag began (in screen pixels), in whole rows. That
    // stays right even when the widget itself moves to stay on screen as it grows.
    private void NextGrip_DragStarted(object sender, DragStartedEventArgs e)
    {
        _dragStartRows = _dragRows = Math.Min(_service.Settings.WidgetNextRows, MostNextRows);
        _dragStartScreenY = MouseScreenY();
        double dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M22 ?? 1;
        _dragPixelsPerRow = NextRowHeight * Scale.ScaleY * dpi;
    }

    private void NextGrip_DragDelta(object sender, DragDeltaEventArgs e)
    {
        int rows = WidgetNextList.RowsAfterDrag(_dragStartRows, MouseScreenY() - _dragStartScreenY, _dragPixelsPerRow, MostNextRows);
        if (rows == _dragRows) return;
        _dragRows = rows;
        ShowNextRows(rows);
    }

    private void NextGrip_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_dragRows != _service.Settings.WidgetNextRows) _service.UpdateSettings(s => s.WidgetNextRows = _dragRows);
    }

    public ObservableCollection<WidgetBillVm> Items { get; } = [];
    public ObservableCollection<MiniDayVm> Days { get; } = [];
    public ObservableCollection<string> WeekdayLetters { get; } = [];

    public void Refresh(bool force = false)
    {
        var settings = _service.Settings;
        var now = _service.Now;
        var today = DateOnly.FromDateTime(now);
        var due = _service.DueNowBills();

        // At midnight, follow the calendar into the new month if it was showing the old "this month".
        if (today != _lastToday)
        {
            if (_calendarMonth == new DateOnly(_lastToday.Year, _lastToday.Month, 1)) _calendarMonth = new DateOnly(today.Year, today.Month, 1);
            _lastToday = today;
        }

        ApplySize();
        CalendarPanel.Visibility = settings.WidgetShowCalendar ? Visibility.Visible : Visibility.Collapsed;
        CalendarButton.SetResourceReference(ForegroundProperty, settings.WidgetShowCalendar ? "Accent" : "TextPrimary");
        CalendarButton.ToolTip = settings.WidgetShowCalendar ? "Hide the calendar" : "Show a calendar of paid and unpaid bills";
        OnTopButton.Content = settings.WidgetOnTop ? "" : ""; // pinned / pin
        OnTopButton.SetResourceReference(ForegroundProperty, settings.WidgetOnTop ? "Accent" : "TextPrimary");
        OnTopButton.ToolTip = settings.WidgetOnTop
            ? "Kept on top of other windows. Click to let it sit behind your apps."
            : "Keep the widget on top of other windows";
        AutomationProperties.SetName(OnTopButton, settings.WidgetOnTop ? "Keep on top (on)" : "Keep on top (off)");

        var next = _service.ComingUpBills();

        var signature = string.Join("|", due.Select(b => $"{b.Id:N}:{BillSchedule.StatusOf(b, settings, now)}:{b.AmountToPay}:{b.Name}"))
                        + $"#{today.DayNumber}#{string.Join(",", next.Select(b => $"{b.Id:N}{b.DueDate}{b.Name}"))}#{settings.WidgetOnTop}"
                        + $"#{settings.WidgetShowCalendar}#{_calendarMonth.DayNumber}";
        Topmost = settings.WidgetOnTop;
        if (!NextGrip.IsDragging) ShowNextRows(settings.WidgetNextRows);

        // Rebuilding the rows would throw away an amount due that's being typed: catch up once it's done.
        if (_editing is not null)
        {
            _refreshWaiting = true;
            return;
        }
        if (!force && signature == _signature) return;
        _signature = signature;

        Items.Clear();
        foreach (var bill in due) Items.Add(new WidgetBillVm { Row = BillRowVm.Create(bill, settings, now) });

        decimal total = due.Sum(b => b.AmountToPay ?? 0);
        SummaryText.Text = due.Count == 0
            ? BillText.LongDate(today)
            : (due.Count == 1 ? "1 bill" : $"{due.Count} bills") + (total > 0 ? " · " + BillText.Amount(total) : "");
        NothingDuePanel.Visibility = due.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        NextHeader.Text = $"Next {BillService.ComingUpDays} days · " + (next.Count == 1 ? "1 bill" : $"{next.Count} bills");
        NextList.Children.Clear();
        foreach (var bill in next)
        {
            var line = new TextBlock
            {
                Text = $"{bill.Name} · {BillText.ShortDate(bill.DueDate, today)} ({BillText.DueText(bill.DueDate, today).ToLowerInvariant()})",
                FontSize = 12.5,
                Height = NextRowHeight,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = bill.AmountToPay is null ? null : BillText.Amount(bill.AmountToPay),
            };
            line.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            NextList.Children.Add(line);
        }
        NextScroller.ScrollToTop();
        NextPanel.Visibility = next.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        // The outline glows amber when bills are due and red when one is overdue.
        string border = due.Any(b => b.DueDate < today) ? "OverdueFg" : due.Count > 0 ? "PopupBorder" : "CardBorder";
        Frame.SetResourceReference(Border.BorderBrushProperty, border);
        Frame.BorderThickness = new Thickness(due.Count > 0 ? 2 : 1.5);

        if (settings.WidgetShowCalendar) BuildCalendar(now, today);
    }

    // ----- Size -----

    private static double ScaleFor(WidgetSize size) => size switch
    {
        WidgetSize.Small => 0.85,
        WidgetSize.Large => 1.2,
        WidgetSize.ExtraLarge => 1.45,
        _ => 1.0,
    };

    private void ApplySize()
    {
        double scale = ScaleFor(_service.Settings.WidgetSize);
        if (Scale.ScaleX == scale) return;
        Scale.ScaleX = scale;
        Scale.ScaleY = scale;
    }

    /// <summary>After growing (bigger size, calendar opened), pull the widget back inside the screen if needed.</summary>
    private void KeepOnScreen()
    {
        if (!IsLoaded || double.IsNaN(Left) || double.IsNaN(Top)) return;
        double right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        double bottom = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        double left = Math.Max(SystemParameters.VirtualScreenLeft, Math.Min(Left, right - ActualWidth));
        double top = Math.Max(SystemParameters.VirtualScreenTop, Math.Min(Top, bottom - ActualHeight));
        if (left != Left) Left = left;
        if (top != Top) Top = top;
    }

    // ----- Mini calendar -----

    private void BuildCalendar(DateTime now, DateOnly today)
    {
        MonthText.Text = _calendarMonth.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
        bool isThisMonth = _calendarMonth.Year == today.Year && _calendarMonth.Month == today.Month;
        MonthText.SetResourceReference(TextBlock.ForegroundProperty, isThisMonth ? "Accent" : "TextPrimary");

        var firstDay = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        int offset = ((int)_calendarMonth.DayOfWeek - (int)firstDay + 7) % 7;
        var start = _calendarMonth.AddDays(-offset);
        var end = start.AddDays(41);

        var byDate = _service.CalendarEntries(start, end)
            .GroupBy(e => e.Date)
            .ToDictionary(g => g.Key, g => g.ToList());

        Days.Clear();
        for (int i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var entries = byDate.TryGetValue(date, out var list) ? list : [];
            Days.Add(MiniDayVm.Create(date, date.Month == _calendarMonth.Month, today, entries));
        }
    }

    private void CalendarButton_Click(object sender, RoutedEventArgs e)
    {
        bool show = !_service.Settings.WidgetShowCalendar;
        if (show)
        {
            var today = _service.Today;
            _calendarMonth = new DateOnly(today.Year, today.Month, 1);
        }
        _service.UpdateSettings(s => s.WidgetShowCalendar = show);
    }

    private void OnTopButton_Click(object sender, RoutedEventArgs e)
    {
        bool onTop = !_service.Settings.WidgetOnTop;
        _service.UpdateSettings(s => s.WidgetOnTop = onTop);
    }

    private void PrevMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(-1);

    private void NextMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(1);

    private void MonthText_Click(object sender, MouseButtonEventArgs e)
    {
        var today = _service.Today;
        _calendarMonth = new DateOnly(today.Year, today.Month, 1);
        e.Handled = true;
        Refresh(force: true);
    }

    private void ShiftMonth(int months)
    {
        _calendarMonth = _calendarMonth.AddMonths(months);
        Refresh(force: true);
    }

    private void Day_MouseEnter(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MiniDayVm day || day.Lines.Count == 0)
        {
            DayPopup.IsOpen = false;
            return;
        }
        DayPopupTitle.Text = BillText.LongDate(day.Date);
        DayPopupLines.ItemsSource = day.Lines;
        DayPopup.PlacementTarget = (UIElement)sender;
        DayPopup.IsOpen = true;
    }

    private void Day_MouseLeave(object sender, MouseEventArgs e) => DayPopup.IsOpen = false;

    // ----- Placement -----

    private void PlaceOnScreen()
    {
        var area = SystemParameters.WorkArea;
        var settings = _service.Settings;
        double width = Root.Width * ScaleFor(settings.WidgetSize);
        double left = settings.WidgetLeft ?? area.Right - width - 16;
        double top = settings.WidgetTop ?? area.Top + 16;

        // Keep it on a screen that still exists.
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (left < screen.Left || left > screen.Right - 80 || top < screen.Top || top > screen.Bottom - 60)
        {
            left = area.Right - width - 16;
            top = area.Top + 16;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = left;
        Top = top;
    }

    private void SavePosition()
    {
        _savePosition.Stop();
        if (double.IsNaN(Left) || double.IsNaN(Top)) return;
        _service.Settings.WidgetLeft = Math.Round(Left);
        _service.Settings.WidgetTop = Math.Round(Top);
        _service.Save();
    }

    // ----- Window behavior -----

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;

        // Tool window: not in Alt+Tab. No-activate: clicking it never pulls it in front of your apps
        // or takes the keyboard away from what you're typing in.
        int style = GetWindowLong(_handle, GwlExStyle);
        SetWindowLong(_handle, GwlExStyle, (style | WsExToolWindow | WsExNoActivate) & ~WsExAppWindow);

        // Win+D / "Show desktop" raises the desktop over every normal window; bring the widget back on top of it.
        _foregroundProc = OnForegroundChanged;
        _foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _foregroundProc, 0, 0, WinEventOutOfContext);
    }

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_handle == IntPtr.Zero || hwnd == IntPtr.Zero) return;
        var name = new StringBuilder(32);
        GetClassName(hwnd, name, name.Capacity);
        var cls = name.ToString();
        if (cls is not ("WorkerW" or "Progman")) return;

        if (IsIconic(_handle)) ShowWindow(_handle, SwShowNoActivate);
        SetWindowPos(_handle, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    // ----- Mouse -----

    private void Frame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;

        if (e.ClickCount == 2)
        {
            App.Instance.ShowMainWindow();
            e.Handled = true;
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The mouse button was already released.
        }
    }

    private void Frame_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenMenu(Frame, PlacementMode.MousePoint);
    }

    private void MenuButton_Click(object sender, RoutedEventArgs e) => OpenMenu(MenuButton, PlacementMode.Bottom);

    private void Paid_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;

        // "Pay" while typing an amount due: keep the amount first, so Mark as paid starts with it.
        var bill = row.Bill;
        if (_editing is not null && !EndAmountDue(save: true, giveBackFocus: false, keepBadText: true)) return;
        BillActions.MarkPaid(null, bill, paidFrom: this);
    }

    // ----- Amount due -----

    private WidgetBillVm? _editing;
    private bool _refreshWaiting;
    private IntPtr _returnFocusTo;

    private static WidgetBillVm? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as WidgetBillVm;

    private void Card_MouseEnter(object sender, MouseEventArgs e)
    {
        if (RowOf(sender) is { } row) row.IsHovered = true;
    }

    private void Card_MouseLeave(object sender, MouseEventArgs e)
    {
        if (RowOf(sender) is { } row) row.IsHovered = false;
    }

    /// <summary>"Due" (or the amount) was clicked: turn it into a box to type the amount due in.</summary>
    private void AmountDue_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var id = row.Bill.Id;
        bool hovered = row.IsHovered;
        if (_editing is not null)
        {
            if (!EndAmountDue(save: true, giveBackFocus: false, keepBadText: true)) return;
            // Saving rebuilds the rows: carry on with the new row for the same bill.
            row = Items.FirstOrDefault(r => r.Bill.Id == id) ?? row;
            row.IsHovered = hovered;
        }

        // Take the keyboard before the box appears, so it can be focused as soon as it shows.
        _editing = row;
        BeginTyping();
        row.EditText = BillText.AmountForEditing(row.Bill.AmountToPay);
        row.HasError = false;
        row.IsEditing = true;
    }

    private void AmountBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox box || !box.IsVisible) return;
        box.Focus();
        box.SelectAll();

        // "Not a number" shows under this box while the row says so.
        AmountErrorPopup.PlacementTarget = box;
        AmountErrorPopup.DataContext = RowOf(box);
    }

    private void AmountBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            EndAmountDue(save: true, giveBackFocus: true, keepBadText: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            EndAmountDue(save: false, giveBackFocus: true);
            e.Handled = true;
        }
    }

    private void AmountBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (RowOf(sender) is { IsEditing: true } row && ReferenceEquals(row, _editing)) EndAmountDue(save: true, giveBackFocus: false);
    }

    /// <summary>
    /// Stops typing an amount due, saving it if asked. Empty removes the amount due. Text that isn't a number
    /// is either kept in the box, marked in red (keepBadText: Enter, or "Pay"), or dropped (clicking away).
    /// Returns false only when bad text was kept.
    /// </summary>
    private bool EndAmountDue(bool save, bool giveBackFocus, bool keepBadText = false)
    {
        if (_editing is not { } row) return true;

        decimal? amount = null;
        bool valid = !save || BillText.TryParseAmount(row.EditText, out amount);
        if (!valid && keepBadText)
        {
            row.HasError = true;
            return false;
        }

        _editing = null;
        row.IsEditing = false;
        row.HasError = false;
        AmountErrorPopup.DataContext = null;
        EndTyping(giveBackFocus);

        bool changed = false;
        if (save && valid && amount != row.Bill.AmountToPay && _service.Find(row.Bill.Id) is { IsCompleted: false })
        {
            try
            {
                changed = _service.SetAmountDue(row.Bill.Id, amount);
            }
            catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
            {
                // The bill was paid or removed meanwhile; nothing to keep.
            }
        }

        if (_refreshWaiting && !changed)
        {
            _refreshWaiting = false;
            Refresh(force: true);
        }
        _refreshWaiting = false;
        return true;
    }

    // The widget normally never takes the keyboard (WS_EX_NOACTIVATE). To type an amount due it has to, just
    // for that moment; afterwards Enter or Esc hands the keyboard back to whatever had it.
    private void BeginTyping()
    {
        if (_handle == IntPtr.Zero) return;
        var foreground = GetForegroundWindow();
        _returnFocusTo = foreground == _handle ? IntPtr.Zero : foreground;
        SetNoActivate(false);
        Activate();
    }

    private void EndTyping(bool giveBackFocus)
    {
        if (_handle == IntPtr.Zero) return;
        SetNoActivate(true);
        var previous = _returnFocusTo;
        _returnFocusTo = IntPtr.Zero;
        if (giveBackFocus && previous != IntPtr.Zero && IsWindow(previous) && GetForegroundWindow() == _handle)
            SetForegroundWindow(previous);
    }

    private void SetNoActivate(bool on)
    {
        int style = GetWindowLong(_handle, GwlExStyle);
        SetWindowLong(_handle, GwlExStyle, on ? style | WsExNoActivate : style & ~WsExNoActivate);
    }

    private void OpenMenu(UIElement target, PlacementMode placement)
    {
        var menu = new ContextMenu { FontSize = 15, FontFamily = new FontFamily("Segoe UI"), PlacementTarget = target, Placement = placement };

        var open = new MenuItem { Header = "Open Ready Bill Reminder", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => App.Instance.ShowMainWindow();
        var add = new MenuItem { Header = "Add a bill…" };
        add.Click += (_, _) => BillActions.AddBill(null);
        var size = new MenuItem { Header = "Size" };
        foreach (var (label, value) in new[]
                 {
                     ("Small", WidgetSize.Small), ("Medium (default)", WidgetSize.Medium),
                     ("Large", WidgetSize.Large), ("Extra large", WidgetSize.ExtraLarge),
                 })
        {
            var choice = new MenuItem { Header = label, IsCheckable = true, IsChecked = _service.Settings.WidgetSize == value };
            choice.Click += (_, _) => _service.UpdateSettings(s => s.WidgetSize = value);
            size.Items.Add(choice);
        }
        var calendar = new MenuItem { Header = "Show calendar", IsCheckable = true, IsChecked = _service.Settings.WidgetShowCalendar };
        calendar.Click += (_, _) => CalendarButton_Click(calendar, new RoutedEventArgs());
        var showNext = new MenuItem
        {
            Header = $"Show next {BillService.ComingUpDays} days",
            IsCheckable = true,
            IsChecked = _service.Settings.WidgetNextRows > 0,
        };
        showNext.Click += (_, _) => _service.UpdateSettings(s => s.WidgetNextRows = showNext.IsChecked ? AppSettings.DefaultWidgetNextRows : 0);
        var onTop = new MenuItem { Header = "Keep on top of other windows", IsCheckable = true, IsChecked = _service.Settings.WidgetOnTop };
        onTop.Click += (_, _) => _service.UpdateSettings(s => s.WidgetOnTop = onTop.IsChecked);
        var hide = new MenuItem { Header = "Hide widget" };
        hide.Click += (_, _) =>
        {
            _service.UpdateSettings(s => s.ShowDesktopWidget = false);
            App.Instance.ShowTrayTip("Desktop widget hidden", "Turn it back on from the tray icon menu or in Settings.");
        };

        menu.Items.Add(open);
        menu.Items.Add(add);
        menu.Items.Add(new Separator());
        menu.Items.Add(size);
        menu.Items.Add(showNext);
        menu.Items.Add(calendar);
        menu.Items.Add(onTop);
        menu.Items.Add(hide);
        menu.IsOpen = true;
    }

    private bool IsInsideButton(DependencyObject? node)
    {
        for (; node is not null && node != Frame; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or ScrollBar or Thumb or TextBoxBase) return true;
        }
        return false;
    }

    // ----- Win32 -----

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}

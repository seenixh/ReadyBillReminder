using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BillReminder.App.Services;
using BillReminder.Core;

namespace BillReminder.App;

public partial class MainWindow : Window
{
    private readonly BillService _service;
    private DateOnly _month;
    private DateOnly _lastToday;
    private int _chipCapacity = 2;
    private string _signature = "";
    private bool _loading = true;
    private bool _restoringSelection;

    internal MainWindow(BillService service)
    {
        _service = service;
        InitializeComponent();
        DataContext = this;

        var today = service.Today;
        _lastToday = today;
        _month = new DateOnly(today.Year, today.Month, 1);
        BuildWeekdayNames();
        RestoreSavedBounds();
        LeftColumn.Width = new GridLength(Math.Clamp(service.Settings.LeftPaneWidth, LeftColumn.MinWidth, LeftColumn.MaxWidth));

        SortBox.SelectedIndex = (int)service.Settings.UpcomingSort;
        ShowPaidBox.IsChecked = service.Settings.ShowPaidBills;
        _loading = false;

        service.Changed += OnServiceChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        BillActions.UndoableActionDone += ShowUndo;
        App.Instance.UpdateChanged += RefreshUpdateBanner;
        Closed += (_, _) =>
        {
            service.Changed -= OnServiceChanged;
            ThemeManager.ThemeChanged -= OnThemeChanged;
            BillActions.UndoableActionDone -= ShowUndo;
            App.Instance.UpdateChanged -= RefreshUpdateBanner;
        };
        StateChanged += OnStateChanged;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;

        Refresh(force: true);
        RefreshUpdateBanner();
    }

    public ObservableCollection<BillRowVm> DueNow { get; } = [];
    public ObservableCollection<BillRowVm> Upcoming { get; } = [];
    public ObservableCollection<CalendarDayVm> Days { get; } = [];
    public ObservableCollection<string> WeekdayNames { get; } = [];

    /// <summary>Rebuilds the lists and calendar when anything visible has changed (data, statuses, or the date).</summary>
    public void Refresh(bool force = false)
    {
        var now = _service.Now;
        var today = DateOnly.FromDateTime(now);

        // Follow the calendar to the new month at midnight if the user was looking at "this month".
        if (today != _lastToday)
        {
            if (_month == new DateOnly(_lastToday.Year, _lastToday.Month, 1)) _month = new DateOnly(today.Year, today.Month, 1);
            _lastToday = today;
        }

        var signature = Signature(now);
        if (!force && signature == _signature) return;
        _signature = signature;

        TodayText.Text = now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        BuildLists(now, today);
        BuildCalendar(now, today);
        UpdateBanners();
    }

    private string Signature(DateTime now)
    {
        var sb = new StringBuilder();
        sb.Append(DateOnly.FromDateTime(now).DayNumber).Append('|').Append(_month.DayNumber);
        foreach (var bill in _service.Bills)
            sb.Append('|').Append(bill.Id.ToString("N")).Append(':').Append((int)BillSchedule.StatusOf(bill, _service.Settings, now));
        return sb.ToString();
    }

    private void BuildLists(DateTime now, DateOnly today)
    {
        var settings = _service.Settings;
        var due = _service.DueNowBills();
        var dueIds = due.Select(b => b.Id).ToHashSet();

        DueNow.Clear();
        foreach (var bill in due) DueNow.Add(BillRowVm.Create(bill, settings, now));
        NothingDuePanel.Visibility = due.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        decimal total = due.Sum(b => b.AmountToPay ?? 0);
        DueSummary.Text = due.Count == 0 ? "" :
            (due.Count == 1 ? "1 bill" : $"{due.Count} bills") + (total > 0 ? " · " + BillText.Amount(total) : "");

        int hiddenCount = _service.Bills.Count(b => b.IsHidden);
        var rest = _service.Bills
            .Where(b => !dueIds.Contains(b.Id)
                        && (!b.IsCompleted || settings.ShowPaidBills)
                        && (!b.IsHidden || settings.ShowHiddenBills))
            .ToList();
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        bool reversed = settings.UpcomingSortReversed;
        int direction = reversed ? -1 : 1;
        static int? LastPaidDay(Bill bill) => BillRowVm.LastPaid(bill)?.PaidOn.DayNumber;

        // Hidden bills (when shown) always go to the bottom.
        var hiddenLast = rest.OrderBy(b => b.IsHidden);
        IEnumerable<Bill> ordered = settings.UpcomingSort switch
        {
            // Most recently paid first (reversed: oldest payment first). Never-paid bills go last.
            UpcomingSort.DatePaid => hiddenLast
                .ThenBy(b => LastPaidDay(b) is null)
                .ThenBy(b => -direction * (LastPaidDay(b) ?? 0))
                .ThenBy(b => b.DueDate)
                .ThenBy(b => b.Name, comparer),
            UpcomingSort.Name => (reversed ? hiddenLast.ThenByDescending(b => b.Name, comparer) : hiddenLast.ThenBy(b => b.Name, comparer))
                .ThenBy(b => b.DueDate),
            // Soonest due first (reversed: latest first). Paid one-time bills go last.
            _ => hiddenLast
                .ThenBy(b => b.IsCompleted)
                .ThenBy(b => b.IsCompleted ? -(LastPaidDay(b) ?? 0) : direction * b.DueDate.DayNumber)
                .ThenBy(b => b.Name, comparer),
        };

        _loading = true;
        ShowHiddenBox.IsChecked = settings.ShowHiddenBills;
        _loading = false;
        ShowHiddenBox.Content = hiddenCount == 1 ? "Show hidden bills (1)" : $"Show hidden bills ({hiddenCount})";
        ShowHiddenBox.Visibility = hiddenCount > 0 || settings.ShowHiddenBills ? Visibility.Visible : Visibility.Collapsed;
        UpdateSortDirectionButton();

        var selectedId = (UpcomingList.SelectedItem as BillRowVm)?.Bill.Id;
        _restoringSelection = true;
        Upcoming.Clear();
        foreach (var bill in ordered) Upcoming.Add(BillRowVm.Create(bill, settings, now));
        if (selectedId is not null) UpcomingList.SelectedItem = Upcoming.FirstOrDefault(r => r.Bill.Id == selectedId);
        _restoringSelection = false;

        int activeCount = _service.Bills.Count(b => !b.IsCompleted && !b.IsHidden);
        UpcomingCount.Text = Upcoming.Count == 0 ? "" : Upcoming.Count.ToString(CultureInfo.CurrentCulture);
        UpcomingEmptyText.Text = _service.Bills.Count == 0
            ? "No bills yet. Click “Add bill” to add your first one."
            : Upcoming.Count > 0 ? ""
            : activeCount > 0 && activeCount == dueIds.Count ? "Everything else is in “Due now” above."
            : hiddenCount > 0 ? "Your other bills are hidden." : "";
        UpcomingEmptyText.Visibility = UpcomingEmptyText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildCalendar(DateTime now, DateOnly today)
    {
        MonthTitle.Text = _month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);

        // Make the month name stand out while the calendar shows the current month.
        bool isCurrentMonth = _month.Year == today.Year && _month.Month == today.Month;
        if (isCurrentMonth)
        {
            MonthTitleBadge.SetResourceReference(Border.BackgroundProperty, "Accent");
            MonthTitle.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
            MonthTitleBadge.ToolTip = "This month";
        }
        else
        {
            MonthTitleBadge.Background = System.Windows.Media.Brushes.Transparent;
            MonthTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            MonthTitleBadge.ToolTip = "Click “Today” to go back to this month";
        }

        var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        int offset = ((int)_month.DayOfWeek - (int)firstDay + 7) % 7;
        var start = _month.AddDays(-offset);
        var end = start.AddDays(41);

        var byDate = _service.CalendarEntries(start, end)
            .GroupBy(e => e.Date)
            .ToDictionary(g => g.Key, g => g.ToList());

        Days.Clear();
        for (int i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var entries = byDate.TryGetValue(date, out var list) ? list : [];
            Days.Add(CalendarDayVm.Create(date, date.Month == _month.Month, today, entries, _chipCapacity));
        }
    }

    private void BuildWeekdayNames()
    {
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        int first = (int)format.FirstDayOfWeek;
        for (int i = 0; i < 7; i++) WeekdayNames.Add(format.AbbreviatedDayNames[(first + i) % 7]);
    }

    private void UpdateBanners()
    {
        TrayTipBanner.Visibility = _service.Settings.TrayTipDismissed ? Visibility.Collapsed : Visibility.Visible;
        bool startupBlocked = !App.Instance.IsCustomDataDirectory && _service.Settings.StartWithWindows
                              && StartupRegistration.IsDisabledInTaskManager();
        StartupWarningBanner.Visibility = startupBlocked ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ShowSaveError(string message)
    {
        SaveErrorText.Text = "Your latest change couldn't be saved to disk: " + message;
        SaveErrorBanner.Visibility = Visibility.Visible;
    }

    private void OnServiceChanged(object? sender, EventArgs e) => Refresh(force: true);

    private void OnThemeChanged() => Refresh(force: true);

    private void UpdateSortDirectionButton()
    {
        var settings = _service.Settings;
        var (natural, reversed) = settings.UpcomingSort switch
        {
            UpcomingSort.DatePaid => ("Newest first", "Oldest first"),
            UpcomingSort.Name => ("A to Z", "Z to A"),
            _ => ("Soonest first", "Latest first"),
        };
        SortDirectionText.Text = settings.UpcomingSortReversed ? reversed : natural;
        SortDirectionGlyph.Text = settings.UpcomingSortReversed ? "" : ""; // up / down arrow
        SortDirectionButton.ToolTip = "Click to show " + (settings.UpcomingSortReversed ? natural : reversed).ToLowerInvariant();
    }

    // ----- Window behavior: minimize/close go to the tray -----

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            SaveBounds();
            Hide();
            App.Instance.OnMainWindowHidden();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (App.Instance.IsExiting) return;

        SaveBounds();
        if (_service.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            App.Instance.OnMainWindowHidden();
        }
        else
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(App.Instance.ExitByUser);
        }
    }

    internal void SaveBounds()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.IsEmpty || bounds.Width < 100 || double.IsNaN(bounds.Left)) return;
        _service.Settings.Window = new WindowBounds { Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height };
        if (LeftColumn.ActualWidth > 0) _service.Settings.LeftPaneWidth = Math.Round(LeftColumn.ActualWidth);
        _service.Save();
    }

    private void RestoreSavedBounds()
    {
        if (_service.Settings.Window is not { } b || b.Width < MinWidth || b.Height < MinHeight) return;

        // Only restore if the window would still be visible (a monitor may have been unplugged).
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var wanted = new Rect(b.Left, b.Top, b.Width, b.Height);
        var visible = Rect.Intersect(screen, wanted);
        if (visible.IsEmpty || visible.Width < 200 || visible.Height < 120) return;

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = b.Left;
        Top = b.Top;
        Width = Math.Min(b.Width, screen.Width);
        Height = Math.Min(b.Height, screen.Height);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            BillActions.AddBill(this);
            e.Handled = true;
        }
        else if (e.Key == Key.PageUp && Keyboard.Modifiers == ModifierKeys.None && !(e.OriginalSource is ListBoxItem or ListBox))
        {
            ShiftMonth(-1);
            e.Handled = true;
        }
        else if (e.Key == Key.PageDown && Keyboard.Modifiers == ModifierKeys.None && !(e.OriginalSource is ListBoxItem or ListBox))
        {
            ShiftMonth(1);
            e.Handled = true;
        }
    }

    // ----- Header and banners -----

    private void AddBill_Click(object sender, RoutedEventArgs e) => BillActions.AddBill(this);

    private void Settings_Click(object sender, RoutedEventArgs e) => BillActions.OpenSettings(this);

    private void RetrySave_Click(object sender, RoutedEventArgs e)
    {
        if (_service.Save()) SaveErrorBanner.Visibility = Visibility.Collapsed;
    }

    private void OpenTaskbarSettings_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:taskbar");

    private void OpenStartupApps_Click(object sender, RoutedEventArgs e) => OpenUri("ms-settings:startupapps");

    private void DismissTrayTip_Click(object sender, RoutedEventArgs e) =>
        _service.UpdateSettings(s => s.TrayTipDismissed = true);

    internal static void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Opening " + uri + " failed", ex);
        }
    }

    // ----- Lists -----

    private static BillRowVm? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as BillRowVm;

    private void RowPaid_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) BillActions.MarkPaid(this, row.Bill);
    }

    private void RowMenu_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        var menu = BillActions.BuildBillMenu(this, row.Bill);
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void BillRow_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        e.Handled = true;
        if (sender is ListBoxItem item) item.IsSelected = true;
        BillActions.Open(BillActions.BuildBillMenu(this, row.Bill), (UIElement)sender);
    }

    private void DueRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && RowOf(sender) is { } row)
        {
            e.Handled = true;
            BillActions.EditBill(this, row.Bill);
        }
    }

    private void UpcomingItem_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowOf(sender) is { } row)
        {
            e.Handled = true;
            BillActions.EditBill(this, row.Bill);
        }
    }

    /// <summary>
    /// Clicking a bill selects it, which expands its payment history. Clicking the same bill again collapses it
    /// (unless the click was on its ⋯ button or inside the history list).
    /// </summary>
    private void UpcomingItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem item || !item.IsSelected || e.ClickCount != 1) return;

        for (var node = e.OriginalSource as DependencyObject; node is not null && node != item; node = Parent(node))
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.ScrollBar
                || node is FrameworkElement { Tag: "History" })
            {
                return;
            }
        }

        item.IsSelected = false;
        e.Handled = true;

        static DependencyObject? Parent(DependencyObject node) =>
            node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
    }

    /// <summary>When a bill is opened, scroll so its whole payment history is visible.</summary>
    private void UpcomingList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringSelection || UpcomingList.SelectedItem is not { } selected) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (UpcomingList.ItemContainerGenerator.ContainerFromItem(selected) is FrameworkElement container)
                container.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void UpcomingList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && UpcomingList.SelectedItem is not null)
        {
            UpcomingList.SelectedItem = null; // collapse the payment history
            e.Handled = true;
            return;
        }

        if (UpcomingList.SelectedItem is not BillRowVm row) return;
        if (e.Key == Key.Enter) BillActions.EditBill(this, row.Bill);
        else if (e.Key == Key.Delete) BillActions.DeleteBill(this, row.Bill);
        else return;
        e.Handled = true;
    }

    private void SortBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SortBox.SelectedIndex < 0) return;
        var sort = (UpcomingSort)SortBox.SelectedIndex;
        if (sort == _service.Settings.UpcomingSort) return;
        _service.UpdateSettings(s =>
        {
            s.UpcomingSort = sort;
            s.UpcomingSortReversed = false; // each sort starts in its natural order
        });
    }

    /// <summary>Shows the sort and filter choices from settings again (after data was restored from a file).</summary>
    internal void ApplyViewSettings()
    {
        _loading = true;
        SortBox.SelectedIndex = (int)_service.Settings.UpcomingSort;
        ShowPaidBox.IsChecked = _service.Settings.ShowPaidBills;
        ShowHiddenBox.IsChecked = _service.Settings.ShowHiddenBills;
        _loading = false;
        Refresh(force: true);
    }

    private void SortDirection_Click(object sender, RoutedEventArgs e) =>
        _service.UpdateSettings(s => s.UpcomingSortReversed = !s.UpcomingSortReversed);

    // ----- Resizable left panes -----

    private void PaneSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) =>
        SaveLeftPaneWidth(LeftColumn.ActualWidth);

    private void PaneSplitter_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        SaveLeftPaneWidth(LeftColumn.ActualWidth); // the splitter can also be moved with the arrow keys

    private void PaneSplitter_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        LeftColumn.Width = new GridLength(AppSettings.DefaultLeftPaneWidth);
        SaveLeftPaneWidth(AppSettings.DefaultLeftPaneWidth);
        e.Handled = true;
    }

    private void SaveLeftPaneWidth(double width)
    {
        if (width <= 0 || double.IsNaN(width)) return;
        width = Math.Round(width);
        if (Math.Abs(width - _service.Settings.LeftPaneWidth) < 1) return;
        _service.Settings.LeftPaneWidth = width;
        _service.Save();
    }

    private void ShowHiddenBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool show = ShowHiddenBox.IsChecked == true;
        if (show != _service.Settings.ShowHiddenBills) _service.UpdateSettings(s => s.ShowHiddenBills = show);
    }

    private void HistoryUndo_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PaymentRowVm payment)
            BillActions.UndoLastPayment(this, payment.Bill);
    }

    // ----- Update bar -----

    private Version? _bannerClosedFor; // "Not now": the bar stays away for this version until the app restarts
    private bool _installingUpdate;

    /// <summary>
    /// The bar about a new version: shown when there is one that doesn't go in by itself (installing by itself is
    /// off, it didn't go in last time, or this copy can't) and that wasn't skipped.
    /// </summary>
    private void RefreshUpdateBanner()
    {
        if (_installingUpdate) return;
        var app = App.Instance;
        if (app.AvailableUpdate is not { } u || app.Skipped(u) || app.GoesInByItself(u) || _bannerClosedFor == u.Version)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateBannerText.Text = $"{AppInfo.Name} {u.VersionText} is available (you have {Updates.CurrentText}). Your bills and settings are kept.";
        InstallUpdateButton.IsEnabled = Updates.FileFor(u) is not null;
        InstallUpdateButton.Content = "Install update";
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (App.Instance.AvailableUpdate is not { } u || _installingUpdate) return;
        _installingUpdate = true;
        InstallUpdateButton.IsEnabled = false;
        var progress = new Progress<double>(p => InstallUpdateButton.Content = $"Downloading… {p:P0}");
        string? error;
        try
        {
            error = await App.Instance.DownloadAndInstallAsync(u, progress, CancellationToken.None); // on success the app restarts
        }
        catch (Exception ex) when (ex is UpdateException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Installing the update failed", ex);
            error = ex.Message;
        }
        _installingUpdate = false;
        if (error is null) return;
        RefreshUpdateBanner();
        BillActions.ShowError(this, "The update couldn't be installed.\n\n" + error + $"\n\nYou can also download it from {AppInfo.ReleasesUrl}");
    }

    private void UpdateNotes_Click(object sender, RoutedEventArgs e) => App.Instance.OpenUpdatesPage();

    private void UpdateBanner_Close_Click(object sender, RoutedEventArgs e)
    {
        _bannerClosedFor = App.Instance.AvailableUpdate?.Version;
        UpdateBanner.Visibility = Visibility.Collapsed;
    }

    // ----- Undo bar (after marking paid or hiding) -----

    private Action? _pendingUndo;
    private System.Windows.Threading.DispatcherTimer? _undoTimer;

    private void ShowUndo(string message, Action undo)
    {
        _pendingUndo = undo;
        UndoBannerText.Text = message;
        UndoBanner.Visibility = Visibility.Visible;

        _undoTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _undoTimer.Tick -= UndoTimer_Tick;
        _undoTimer.Tick += UndoTimer_Tick;
        _undoTimer.Stop();
        _undoTimer.Start();
    }

    private void UndoTimer_Tick(object? sender, EventArgs e) => HideUndo();

    private void HideUndo()
    {
        _undoTimer?.Stop();
        _pendingUndo = null;
        UndoBanner.Visibility = Visibility.Collapsed;
    }

    private void UndoBanner_Undo_Click(object sender, RoutedEventArgs e)
    {
        var undo = _pendingUndo;
        HideUndo();
        try
        {
            undo?.Invoke();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            BillActions.ShowError(this, ex.Message);
        }
    }

    private void UndoBanner_Close_Click(object sender, RoutedEventArgs e) => HideUndo();

    private void ShowPaidBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool show = ShowPaidBox.IsChecked == true;
        if (show != _service.Settings.ShowPaidBills) _service.UpdateSettings(s => s.ShowPaidBills = show);
    }

    // ----- Calendar -----

    private void PrevMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(-1);

    private void NextMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(1);

    private void ThisMonth_Click(object sender, RoutedEventArgs e)
    {
        var today = _service.Today;
        _month = new DateOnly(today.Year, today.Month, 1);
        Refresh(force: true);
    }

    private void ShiftMonth(int months)
    {
        _month = _month.AddMonths(months);
        Refresh(force: true);
    }

    private void CalendarGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ShiftMonth(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void LeftPane_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // "Due now" may use up to about half the pane; "Upcoming" always keeps the rest.
        DueScroll.MaxHeight = Math.Max(130, LeftPane.ActualHeight * 0.5 - 60);
    }

    private void CalendarGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // How many bill chips fit in a day cell (day number ≈ 25px, each chip ≈ 21px).
        double cellHeight = CalendarGrid.ActualHeight / 6;
        int capacity = Math.Max(1, (int)((cellHeight - 27) / 21));
        if (capacity == _chipCapacity) return;
        _chipCapacity = capacity;
        Refresh(force: true);
    }

    private void Chip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ChipVm chip) return;
        e.Handled = true;
        BillActions.Open(BillActions.BuildBillMenu(this, chip.Entry.Bill, chip.Entry), (UIElement)sender);
    }

    private void Day_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CalendarDayVm day) return;
        e.Handled = true;
        BillActions.Open(BillActions.BuildDayMenu(this, day.Date, day.Entries), (UIElement)sender);
    }
}

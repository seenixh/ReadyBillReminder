using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using BillReminder.App.Services;
using BillReminder.App.Views;
using BillReminder.Core;

namespace BillReminder.App;

public partial class App : Application
{
    private SingleInstance? _singleInstance;
    private TrayIcon? _tray;
    private ReminderScheduler? _scheduler;
    private MainWindow? _mainWindow;
    private ReminderPopup? _popup;
    private DesktopWidget? _widget;
    private bool _exiting;

    public static App Instance => (App)Current;

    internal BillService Service { get; private set; } = null!;

    /// <summary>Folder holding bills.json, its backups, and the log.</summary>
    public string DataDirectory { get; private set; } = "";

    /// <summary>True when started with --data-dir (a separate copy, e.g. for testing): it won't register itself to start with Windows.</summary>
    public bool IsCustomDataDirectory { get; private set; }

    public bool IsExiting => _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DataDirectory = ResolveDataDirectory(e.Args, out bool custom);
        IsCustomDataDirectory = custom;
        Log.Initialize(DataDirectory);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };

        _singleInstance = SingleInstance.TryAcquire(InstanceId(DataDirectory), () => Dispatcher.BeginInvoke(ShowMainWindow));
        if (_singleInstance is null)
        {
            Shutdown();
            return;
        }

        var store = new JsonDataStore(DataDirectory);
        LoadResult load;
        while (true)
        {
            try
            {
                load = store.Load();
            }
            catch (Exception ex)
            {
                Log.Error("Loading data failed", ex);
                MessageBox.Show($"Ready Bill Reminder couldn't open its data folder:\n{DataDirectory}\n\n{ex.Message}",
                    "Ready Bill Reminder", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }

            if (load.Blocked is null) break;

            // Never start without the real bills: it would look like they were gone, and a later save could
            // overwrite them with an empty list.
            Log.Error("Bills couldn't be reached: " + load.Blocked, null);
            var answer = MessageBox.Show(
                "Ready Bill Reminder can't open your bills right now, so it hasn't started. Your bills are safe.\n\n" +
                load.Blocked + "\n\n" +
                $"Your bills are in:\n{store.DataPath}\n\n" +
                "Close any program that might be using that file and click Retry. If this keeps happening, " +
                "start Ready Bill Reminder from the Start menu.",
                "Ready Bill Reminder", MessageBoxButton.RetryCancel, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Retry)
            {
                Shutdown();
                return;
            }
        }

        Service = new BillService(store, new SystemClock(), load.Data);
        Service.SaveFailed += (_, ex) => Dispatcher.BeginInvoke(() => OnSaveFailed(ex));
        Service.Changed += (_, _) => OnServiceChanged();
        if (load.Recovered) Service.Save();
        Log.Info($"Started with {Service.Bills.Count} bill(s). Data: {store.DataPath}");

        ThemeManager.Initialize(Service.Settings.Theme);
        ThemeManager.ThemeChanged += () =>
        {
            _popup?.Refresh();
            _widget?.Refresh(force: true);
        };

        ApplyStartupRegistration();

        _tray = new TrayIcon();
        _tray.OpenRequested += ShowMainWindow;
        _tray.DismissGlowRequested += () => Service.DismissGlow();
        _tray.AddBillRequested += () => BillActions.AddBill(VisibleMainWindow);
        _tray.SettingsRequested += () => BillActions.OpenSettings(VisibleMainWindow);
        _tray.ExitRequested += ConfirmExit;
        _tray.IsWidgetShown = () => Service.Settings.ShowDesktopWidget;
        _tray.WidgetToggleRequested += () => Service.UpdateSettings(s => s.ShowDesktopWidget = !s.ShowDesktopWidget);

        BillActions.DialogClosed += () => _popup?.Refresh();

        _scheduler = new ReminderScheduler(Service, Dispatcher);
        _scheduler.Checked += OnRemindersChecked;
        _scheduler.Checked += _ => RunScheduledBackupIfDue();

        bool startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startInTray) ShowMainWindow();
        SyncWidget();

        if (load.Warning is not null)
            MessageBox.Show(load.Warning, "Ready Bill Reminder", MessageBoxButton.OK, MessageBoxImage.Warning);

        _scheduler.Start();
        StartUpdateChecks();
    }

    // ----- Updates -----

    internal UpdateService Updates { get; } = new();
    private DispatcherTimer? _updateTimer;
    private Version? _announcedUpdate;

    /// <summary>Checks GitHub for a newer release shortly after start-up and then about once a day.</summary>
    private void StartUpdateChecks()
    {
        Updates.UpdateAvailable += release =>
        {
            _mainWindow?.ShowUpdateAvailable(release);
            if (_announcedUpdate == release.Version) return;
            _announcedUpdate = release.Version;
            _tray?.ShowBalloon($"Update available: {AppInfo.Name} {Releases.Normalize(release.Version).ToString(3)}",
                "Open the app to install it. Your bills and settings are kept.", warning: false);
        };

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            var settings = Service.Settings;
            if (!settings.AutoCheckForUpdates) return;
            if (settings.LastUpdateCheck is { } last && DateTime.Now - last < TimeSpan.FromHours(20)) return;
            var result = await Updates.CheckAsync();
            if (result.Outcome != UpdateCheckOutcome.Failed)
            {
                settings.LastUpdateCheck = DateTime.Now;
                Service.Save();
            }
        };
        _updateTimer.Start();
    }

    /// <summary>Downloads and verifies the update, starts its installer, then closes the app so it can be replaced.</summary>
    internal async Task<bool> InstallUpdateAsync(ReleaseInfo release, Window? owner, IProgress<double>? progress)
    {
        try
        {
            var installer = await Updates.DownloadInstallerAsync(release, progress, CancellationToken.None);
            Log.Info($"Installing update {release.Tag} from {installer}");
            UpdateService.LaunchInstaller(installer);
            ExitApp();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                                       or System.Net.Http.HttpRequestException or TaskCanceledException
                                       or System.ComponentModel.Win32Exception)
        {
            Log.Error("Installing the update failed", ex);
            BillActions.ShowError(owner, "The update couldn't be installed.\n\n" + ex.Message +
                                          $"\n\nYou can also download it from {AppInfo.ReleasesUrl}");
            return false;
        }
    }

    // ----- Backups and restore -----

    private bool _backupRunning;
    private bool _backupFailureAnnounced;

    /// <summary>
    /// Makes the daily backup when it's due. Runs after every reminder check (every 15 seconds, and right after the
    /// PC wakes up), so a backup missed while the PC was off or asleep is made as soon as it's back.
    /// </summary>
    private void RunScheduledBackupIfDue()
    {
        if (_backupRunning || _exiting) return;
        var settings = Service.Settings;
        if (!BackupSchedule.IsDue(settings, Service.Now)) return;
        _ = RunBackupAsync(settings.BackupFolder!, settings.BackupsToKeep, scheduled: true);
    }

    /// <summary>
    /// Saves a backup of everything into the folder. The file is written on a background thread, because a network
    /// or USB folder can be slow or hang. Returns the new file, or the reason it failed.
    /// </summary>
    internal async Task<(string? Path, string? Error)> RunBackupAsync(string folder, int keep, bool scheduled)
    {
        if (_backupRunning) return (null, "A backup is already being made.");
        _backupRunning = true;
        var bytes = DataFiles.Serialize(Service.Data);
        var now = Service.Now;
        var settings = Service.Settings;
        try
        {
            var path = await Task.Run(() => DataFiles.WriteBackup(bytes, folder, now, keep));
            settings.LastBackupAt = now;
            settings.LastBackupAttemptAt = now;
            settings.LastBackupError = null;
            Service.Save();
            Log.Info($"Backup saved: {path}");
            if (_backupFailureAnnounced) ShowTrayTip("Backups are working again", $"Your data was backed up to {folder}.");
            _backupFailureAnnounced = false;
            return (path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            settings.LastBackupAttemptAt = now;
            settings.LastBackupError = ex.Message;
            Service.Save();
            Log.Error($"Backup to {folder} failed", ex);
            if (scheduled && !_backupFailureAnnounced)
            {
                _backupFailureAnnounced = true;
                _tray?.ShowBalloon("Automatic backup failed",
                    $"Your data couldn't be saved to {folder}. It will try again in an hour. Details are in Settings.", warning: true);
            }
            return (null, ex.Message);
        }
        finally
        {
            _backupRunning = false;
        }
    }

    /// <summary>
    /// Replaces everything with data restored from an export or backup, after saving what's there now as a copy in the
    /// data folder. Returns why it couldn't, or null when it's done.
    /// </summary>
    internal string? RestoreData(AppData restored, string sourcePath)
    {
        var copy = Path.Combine(DataDirectory, $"bills.before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try
        {
            DataFiles.Write(Service.Data, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("Saving a copy before restoring failed", ex);
            return "Nothing was changed: a copy of your current data couldn't be saved first.\n\n" + ex.Message;
        }

        Service.ReplaceData(restored);
        Log.Info($"Restored {Service.Bills.Count} bill(s) from {sourcePath}. The previous data was saved as {copy}");

        ThemeManager.Apply(Service.Settings.Theme);
        ApplyStartupRegistration();
        _mainWindow?.ApplyViewSettings();
        SyncWidget();
        CheckRemindersNow();
        return null;
    }

    private Window? VisibleMainWindow => _mainWindow is { IsVisible: true } ? _mainWindow : null;

    public void ShowMainWindow()
    {
        if (_exiting) return;
        _mainWindow ??= new MainWindow(Service);
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _mainWindow.Topmost = true;  // reliably bring it in front of other apps
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    /// <summary>Called by the main window when it is hidden to the tray.</summary>
    internal void OnMainWindowHidden()
    {
        if (Service.Settings.TrayRunningTipShown || _tray is null) return;
        _tray.ShowBalloon("Ready Bill Reminder is still running",
            "It keeps watching your bills from the system tray. Right-click the tray icon for options.", warning: false);
        Service.Settings.TrayRunningTipShown = true;
        Service.Save();
    }

    internal void ApplyStartupRegistration()
    {
        if (IsCustomDataDirectory) return;
        try
        {
            StartupRegistration.Apply(Service.Settings.StartWithWindows);
        }
        catch (Exception ex)
        {
            Log.Error("Updating the start-with-Windows entry failed", ex);
        }
    }

    internal void CheckRemindersNow() => _scheduler?.CheckNow();

    internal void ShowTrayTip(string title, string text) => _tray?.ShowBalloon(title, text, warning: false);

    /// <summary>Shows or closes the desktop widget to match the setting.</summary>
    private void SyncWidget()
    {
        if (_exiting) return;
        if (Service.Settings.ShowDesktopWidget)
        {
            if (_widget is null)
            {
                _widget = new DesktopWidget(Service);
                _widget.Closed += (sender, _) =>
                {
                    if (ReferenceEquals(_widget, sender)) _widget = null;
                };
                _widget.Show();
            }
            else
            {
                _widget.Refresh(force: true);
            }
        }
        else if (_widget is { } widget)
        {
            _widget = null;
            widget.Close();
        }
    }

    internal void ShowTestReminder()
    {
        _tray?.ShowBalloon("Test reminder", "Notifications are working. Real reminders look like this.", warning: false);
        if (Service.Settings.ShowReminderPopup) new ReminderPopup(Service, isTest: true).Show();
    }

    private void OnServiceChanged()
    {
        RefreshIndicators();
        _popup?.Refresh();
        SyncWidget();

        // A bill that was just added or edited may already be inside its reminder window: announce it now
        // rather than at the next 15-second check.
        Dispatcher.BeginInvoke(() => _scheduler?.CheckNow(), DispatcherPriority.Background);
    }

    private void OnRemindersChecked(List<ReminderNotice> notices)
    {
        RefreshIndicators();
        _mainWindow?.Refresh();
        _popup?.Refresh();
        _widget?.Refresh();

        if (notices.Count == 0) return;
        Log.Info("Reminder shown: " + string.Join(", ", notices.Select(n => $"{n.Bill.Name} (due {n.Bill.DueDate:yyyy-MM-dd}, {n.Status})")));

        var (title, text) = DescribeNotices(notices);
        _tray?.ShowBalloon(title, text, warning: notices.Any(n => n.Status is BillStatus.Overdue or BillStatus.DueToday));

        if (Service.Settings.ShowReminderPopup)
        {
            if (_popup is null)
            {
                _popup = new ReminderPopup(Service);
                _popup.Closed += (_, _) => _popup = null;
                _popup.Show();
            }
            else
            {
                _popup.Refresh();
            }
        }
    }

    private void RefreshIndicators()
    {
        if (_tray is null) return;
        var glowing = Service.GlowingBills();
        _tray.SetGlow(Service.GlowLevel, glowing.Count);

        var due = Service.DueNowBills();
        var today = Service.Today;
        int overdue = due.Count(b => b.DueDate < today);
        string tip = due.Count switch
        {
            0 => "Ready Bill Reminder\nNothing due at the moment",
            1 => $"Ready Bill Reminder\n{due[0].Name}: {BillText.DueText(due[0].DueDate, today).ToLowerInvariant()}",
            _ => $"Ready Bill Reminder\n{due.Count} bills due" + (overdue > 0 ? $", {overdue} overdue" : ""),
        };
        _tray.SetTooltip(tip);
    }

    private (string Title, string Text) DescribeNotices(List<ReminderNotice> notices)
    {
        var today = Service.Today;
        if (notices.Count == 1)
        {
            var bill = notices[0].Bill;
            var due = BillText.DueText(bill.DueDate, today);
            var title = $"{bill.Name}: {char.ToLowerInvariant(due[0])}{due[1..]}";
            var amount = bill.AmountToPay is null ? "" : BillText.Amount(bill.AmountToPay) + " · ";
            return (title, $"{amount}Due {BillText.LongDate(bill.DueDate)}. Click to open Ready Bill Reminder.");
        }

        var lines = notices
            .OrderBy(n => n.Bill.DueDate)
            .Take(4)
            .Select(n => $"{n.Bill.Name}: {BillText.DueText(n.Bill.DueDate, today).ToLowerInvariant()}")
            .ToList();
        if (notices.Count > 4) lines.Add($"…and {notices.Count - 4} more");
        return ($"{notices.Count} bills need your attention", string.Join("\n", lines));
    }

    private void OnSaveFailed(Exception ex)
    {
        Log.Error("Saving failed", ex);
        _mainWindow?.ShowSaveError(ex.Message);
        _tray?.ShowBalloon("Ready Bill Reminder couldn't save", "Your latest change may not be saved. Open the app for details.", warning: true);
    }

    private void ConfirmExit()
    {
        var message = "Exit Ready Bill Reminder?\n\nWhile it's closed you won't get any bill reminders or tray glow. " +
                      "Missed reminders will show the next time it starts.";
        if (BillActions.Confirm(VisibleMainWindow, message, "Exit Ready Bill Reminder", MessageBoxImage.Question))
            ExitApp();
    }

    internal void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        Log.Info("Exiting");

        _scheduler?.Dispose();
        _popup?.Close();
        _widget?.Close();
        _mainWindow?.SaveBounds();
        Service?.Save();
        _tray?.Dispose();
        _mainWindow?.Close();
        _singleInstance?.Dispose();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Log.Info($"Windows session ending ({e.ReasonSessionEnding})");
        _mainWindow?.SaveBounds();
        Service?.Save();
        _tray?.Dispose();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _scheduler?.Dispose();
        _tray?.Dispose(); // never leave a ghost icon in the tray
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Stay alive: a crashed reminder app is worse than a glitch.
        Log.Error("Unexpected error", e.Exception);
        e.Handled = true;
        try
        {
            MessageBox.Show("Something unexpected went wrong, but Ready Bill Reminder is still running.\n\n" + e.Exception.Message,
                "Ready Bill Reminder", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch
        {
        }
    }

    private static string ResolveDataDirectory(string[] args, out bool custom)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                custom = true;
                return Path.GetFullPath(args[i + 1]);
            }
        }

        custom = false;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BillReminder");
    }

    private static string InstanceId(string dataDirectory)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(dataDirectory.ToUpperInvariant()));
        return "BillReminder-" + Convert.ToHexString(hash, 0, 8);
    }
}

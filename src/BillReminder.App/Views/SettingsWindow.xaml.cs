using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BillReminder.App.Celebrations;
using BillReminder.App.Services;
using BillReminder.Core;

namespace BillReminder.App.Views;

public partial class SettingsWindow : Window
{
    private readonly BillService _service;
    private readonly AppTheme _originalTheme;
    private bool _saved;
    private bool _loading = true;

    internal SettingsWindow(BillService service, bool openUpdates = false)
    {
        _service = service;
        InitializeComponent();
        _pages = [GeneralPage, RemindersPage, WidgetPage, AnimationPage, BackupPage, LogsPage, UpdatesPage];
        PageList.SelectedIndex = openUpdates ? _pages.Length - 1 : 0;

        var s = service.Settings;
        _originalTheme = s.Theme;
        foreach (var palette in ThemePalettes.All) ThemeBox.Items.Add(palette.DisplayName);
        ThemeBox.SelectedIndex = Math.Max(0, ThemePalettes.All.ToList().FindIndex(p => p.Theme == s.Theme));
        _loading = false;

        // Cancel (or closing the window) puts the previous theme back.
        Closed += (_, _) =>
        {
            if (!_saved && ThemeManager.Current.Theme != _originalTheme) ThemeManager.Apply(_originalTheme);
        };

        for (int minutes = 0; minutes < 24 * 60; minutes += 30)
            TimeBox.Items.Add(BillText.Time(new TimeOnly(minutes / 60, minutes % 60)));
        TimeBox.Text = BillText.Time(s.DefaultRemindTime);
        DaysBox.Value = s.DefaultRemindDaysBefore;
        RepeatBox.IsChecked = s.RepeatDailyUntilPaid;
        PopupBox.IsChecked = s.ShowReminderPopup;
        FlashBox.IsChecked = s.FlashTrayIcon;
        StartupBox.IsChecked = s.StartWithWindows;
        CloseToTrayBox.IsChecked = s.CloseToTray;
        WidgetBox.IsChecked = s.ShowDesktopWidget;
        WidgetOnTopBox.IsChecked = s.WidgetOnTop;
        WidgetOnTopBox.IsEnabled = s.ShowDesktopWidget;
        WidgetSizeBox.SelectedIndex = (int)s.WidgetSize;
        WidgetSizeBox.IsEnabled = s.ShowDesktopWidget;
        DataPathBox.Text = Path.Combine(App.Instance.DataDirectory, JsonDataStore.FileName);

        // Paid animation
        AnimationBox.IsChecked = s.PlayPaidAnimation;
        foreach (var (_, name) in Celebration.Choices) AnimationKindBox.Items.Add(name);
        AnimationKindBox.SelectedIndex = Math.Max(0, Celebration.Choices.ToList().FindIndex(c => c.Kind == s.PaidAnimation));
        AnimationSpeedBox.SelectedIndex = (int)s.PaidAnimationSpeed;
        AnimationPlaceBox.SelectedIndex = (int)s.PaidAnimationPlace;
        SoundBox.IsChecked = s.PlayPaidSound;

        // Backup & export
        BackupBox.IsChecked = s.ScheduledBackupEnabled;
        SetBackupFolder(s.BackupFolder);
        for (int minutes = 0; minutes < 24 * 60; minutes += 30)
            BackupTimeBox.Items.Add(BillText.Time(new TimeOnly(minutes / 60, minutes % 60)));
        BackupTimeBox.Text = BillText.Time(s.BackupTime);
        BackupKeepBox.Maximum = AppSettings.MaxBackupsToKeep;
        BackupKeepBox.Value = s.BackupsToKeep;
        ShowBackupStatus();

        // Updates
        VersionText.Text = $"Version {Updates.CurrentText}";
        AutoUpdateBox.IsChecked = s.AutoCheckForUpdates;
        AutoInstallBox.IsChecked = s.InstallUpdatesAutomatically;
        UpdateStatusText.Text = s.LastUpdateCheck is { } last ? $"Last checked {When(last)}." : "Not checked yet.";
        ShowUpdate();
        App.Instance.UpdateChanged += ShowUpdate;
        Closed += (_, _) =>
        {
            App.Instance.UpdateChanged -= ShowUpdate;
            _downloading?.Cancel(); // closing the window stops a download
        };

        // Don't grow taller than the screen; the page scrolls instead.
        MaxHeight = SystemParameters.WorkArea.Height - 40;

        if (App.Instance.IsCustomDataDirectory)
        {
            StartupBox.IsEnabled = false;
            StartupHint.Text = "Not available for this copy (it was started with a custom data folder).";
        }
        else if (StartupRegistration.IsDisabledInTaskManager())
        {
            StartupHint.Text = "Windows currently blocks this in Settings › Apps › Startup. Turn “Ready Bill Reminder” on there.";
            StartupHint.Foreground = Palette.Get("RemindFg");
        }
        else
        {
            StartupHint.Text = "Starts quietly in the tray, so no reminder is missed after a restart.";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!BillText.TryParseTime(TimeBox.Text, out var time))
        {
            ShowError("Please enter a default reminder time like 9:00 AM.", RemindersPage, TimeBox);
            return;
        }

        if (!BillText.TryParseTime(BackupTimeBox.Text, out var backupTime))
        {
            ShowError("Please enter a backup time like 8:00 PM.", BackupPage, BackupTimeBox);
            return;
        }

        bool backupOn = BackupBox.IsChecked == true;
        if (backupOn && _backupFolder is null)
        {
            ShowError("Please choose a folder for the automatic backups.", BackupPage);
            return;
        }

        bool closeToTray = CloseToTrayBox.IsChecked == true;
        if (!closeToTray && _service.Settings.CloseToTray)
        {
            var message = "With this off, closing the window exits Ready Bill Reminder and no reminders will appear until you open it again.\n\nTurn it off anyway?";
            if (!BillActions.Confirm(this, message, "Keep running in the tray", MessageBoxImage.Warning))
                return;
        }

        var theme = SelectedTheme;
        var old = _service.Settings;
        // Newly switched on, or pointed at another folder: make the first backup there right away.
        bool backupNow = backupOn && (!old.ScheduledBackupEnabled || !SameFolder(old.BackupFolder, _backupFolder));
        _saved = true;
        _service.UpdateSettings(s =>
        {
            s.Theme = theme;
            s.ShowDesktopWidget = WidgetBox.IsChecked == true;
            s.WidgetOnTop = WidgetOnTopBox.IsChecked == true;
            s.PlayPaidAnimation = AnimationBox.IsChecked == true;
            s.PaidAnimation = SelectedAnimation;
            s.PaidAnimationSpeed = SelectedSpeed;
            s.PaidAnimationPlace = SelectedPlace;
            s.PlayPaidSound = SoundBox.IsChecked == true;
            s.ScheduledBackupEnabled = backupOn;
            s.BackupFolder = _backupFolder;
            s.BackupTime = backupTime;
            s.BackupsToKeep = BackupKeepBox.Value;
            if (backupNow)
            {
                s.LastBackupError = null;
                s.LastBackupAttemptAt = null;
            }
            s.AutoCheckForUpdates = AutoUpdateBox.IsChecked == true;
            s.InstallUpdatesAutomatically = AutoInstallBox.IsChecked == true;
            if (WidgetSizeBox.SelectedIndex >= 0) s.WidgetSize = (WidgetSize)WidgetSizeBox.SelectedIndex;
            s.DefaultRemindTime = time;
            s.DefaultRemindDaysBefore = DaysBox.Value;
            s.RepeatDailyUntilPaid = RepeatBox.IsChecked == true;
            s.ShowReminderPopup = PopupBox.IsChecked == true;
            s.FlashTrayIcon = FlashBox.IsChecked == true;
            s.StartWithWindows = StartupBox.IsChecked == true;
            s.CloseToTray = closeToTray;
        });

        App.Instance.ApplyStartupRegistration();
        App.Instance.CheckRemindersNow();
        App.Instance.RaiseUpdateChanged(); // the update switches decide whether the main window's bar shows
        if (backupNow) _ = App.Instance.RunBackupAsync(_backupFolder!, BackupKeepBox.Value, scheduled: true);
        DialogResult = true;
    }

    /// <summary>Shows why Save didn't work (next to the Save button), on the page with the setting to fix.</summary>
    private void ShowError(string message, StackPanel page, Control? field = null)
    {
        ShowPage(page);
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        if (field is null) return;
        UpdateLayout(); // the page was just shown; lay it out so the field can take focus
        field.Focus();
        field.BringIntoView();
    }

    // ----- Pages -----

    // In the same order as the list of pages on the left.
    private readonly StackPanel[] _pages;

    private void ShowPage(StackPanel page) => PageList.SelectedIndex = Array.IndexOf(_pages, page);

    internal void ShowUpdatesPage() => ShowPage(UpdatesPage);

    internal void ShowRemindersPage() => ShowPage(RemindersPage);

    internal void ShowLogsPage() => ShowPage(LogsPage);

    private void PageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_pages is null) return; // still loading
        if (PageList.SelectedIndex < 0)
        {
            // Keep one page open: Ctrl+click on the open page would otherwise unselect it.
            PageList.SelectedItem = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : PageList.Items[0];
            return;
        }
        for (int i = 0; i < _pages.Length; i++)
            _pages[i].Visibility = i == PageList.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        PageScroller.ScrollToTop();
        if (_pages[PageList.SelectedIndex] == LogsPage) ShowLog();
    }

    /// <summary>Ctrl+Tab and Ctrl+Page Down go to the next page; with Shift, or Ctrl+Page Up, to the previous one.</summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        int step = e.Key switch
        {
            Key.Tab => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1,
            Key.PageDown => 1,
            Key.PageUp => -1,
            _ => 0,
        };
        if (step == 0) return;
        PageList.SelectedIndex = (PageList.SelectedIndex + step + _pages.Length) % _pages.Length;
        e.Handled = true;
    }

    // ----- Paid animation -----

    private PaidAnimation SelectedAnimation =>
        AnimationKindBox.SelectedIndex >= 0 ? Celebration.Choices[AnimationKindBox.SelectedIndex].Kind : PaidAnimation.Confetti;

    private AnimationSpeed SelectedSpeed =>
        AnimationSpeedBox.SelectedIndex >= 0 ? (AnimationSpeed)AnimationSpeedBox.SelectedIndex : AnimationSpeed.Normal;

    private AnimationPlace SelectedPlace =>
        AnimationPlaceBox.SelectedIndex >= 0 ? (AnimationPlace)AnimationPlaceBox.SelectedIndex : AnimationPlace.FullScreen;

    /// <summary>Plays the chosen animation as it would be: "only inside" plays it in this Settings window.</summary>
    private void PreviewAnimation_Click(object sender, RoutedEventArgs e)
    {
        var stage = SelectedPlace == AnimationPlace.InsideWindow ? CelebrationStage.Inside(this) : null;
        CelebrationPlayer.Play(SelectedAnimation, SelectedSpeed, SoundBox.IsChecked == true,
            stage ?? CelebrationStage.FullScreen(CelebrationPlayer.ScreenBoundsOf(this)), $"Sample bill · {_service.Today:MMM d, yyyy}");
    }

    // ----- Backup & export -----

    private string? _backupFolder;

    private void SetBackupFolder(string? folder)
    {
        _backupFolder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        BackupFolderBox.Text = _backupFolder ?? "No folder chosen yet";
    }

    private static bool SameFolder(string? a, string? b)
    {
        if (a is null || b is null) return a == b;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private void ShowBackupStatus()
    {
        var s = _service.Settings;
        var now = _service.Now;
        var today = DateOnly.FromDateTime(now);
        string When(DateTime t) => $"{BillText.ShortDate(DateOnly.FromDateTime(t), today)} at {BillText.Time(TimeOnly.FromDateTime(t))}";

        bool failed = s.LastBackupError is not null && s.LastBackupAttemptAt is { } attempt && (s.LastBackupAt is null || attempt > s.LastBackupAt);
        string text = failed
            ? $"The last backup failed ({When(s.LastBackupAttemptAt!.Value)}): {s.LastBackupError}"
            : s.LastBackupAt is { } last ? $"Last backup: {When(last)}." : "No backups made yet.";
        if (s.ScheduledBackupEnabled && s.BackupFolder is not null)
        {
            text += BackupSchedule.IsDue(s, now)
                ? " The next one will be made in a moment."
                : $" Next: {When(BackupSchedule.NextScheduledMoment(s.BackupTime, now))}.";
        }

        BackupStatusText.Text = text;
        if (failed) BackupStatusText.Foreground = Palette.Get("OverdueFg");
        else BackupStatusText.ClearValue(TextBlock.ForegroundProperty);
    }

    private void ShowTransferStatus(string text, bool error = false)
    {
        TransferStatusText.Text = text;
        TransferStatusText.Visibility = Visibility.Visible;
        if (error) TransferStatusText.Foreground = Palette.Get("OverdueFg");
        else TransferStatusText.ClearValue(TextBlock.ForegroundProperty);
    }

    private void ChooseBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PickBackupFolder() is { } folder) SetBackupFolder(folder);
    }

    private string? PickBackupFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for your backups" };
        if (_backupFolder is not null && Directory.Exists(_backupFolder)) dialog.InitialDirectory = _backupFolder;
        if (dialog.ShowDialog(this) != true) return null;

        var folder = dialog.FolderName;
        var dataFolder = Path.GetFullPath(App.Instance.DataDirectory).TrimEnd('\\') + "\\";
        if ((Path.GetFullPath(folder).TrimEnd('\\') + "\\").StartsWith(dataFolder, StringComparison.OrdinalIgnoreCase))
        {
            BillActions.ShowError(this, "Please pick a folder outside Ready Bill Reminder's own data folder, so a backup is still there if that folder is lost.");
            return null;
        }
        if (DataFiles.CheckFolderWritable(folder) is { } problem)
        {
            BillActions.ShowError(this, $"Backups can't be saved in that folder:\n{folder}\n\n{problem}");
            return null;
        }
        return folder;
    }

    private async void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        var folder = _backupFolder ?? PickBackupFolder();
        if (folder is null) return;
        SetBackupFolder(folder);

        BackupNowButton.IsEnabled = false;
        ShowTransferStatus("Backing up…");
        var (path, error) = await App.Instance.RunBackupAsync(folder, BackupKeepBox.Value, scheduled: false);
        BackupNowButton.IsEnabled = true;
        if (error is null) ShowTransferStatus($"Backed up to {path}");
        else ShowTransferStatus("The backup failed: " + error, error: true);
        ShowBackupStatus();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export your Ready Bill Reminder data",
            FileName = DataFiles.ExportFileName(_service.Today),
            DefaultExt = ".json",
            AddExtension = true,
            Filter = "Ready Bill Reminder data (*.json)|*.json",
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            DataFiles.Write(_service.Data, dialog.FileName);
            Log.Info($"Exported {_service.Bills.Count} bill(s) to a file");
            ShowTransferStatus($"Exported {Count(_service.Bills.Count, "bill")} with their payment history and your settings to {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Warn("Export failed", ex);
            ShowTransferStatus("The export failed: " + ex.Message, error: true);
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Restore from an export or a backup",
            Filter = "Ready Bill Reminder data (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            InitialDirectory = _backupFolder is not null && Directory.Exists(_backupFolder)
                ? _backupFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;

        AppData restored;
        try
        {
            restored = DataFiles.Read(dialog.FileName);
        }
        catch (InvalidDataException ex)
        {
            Log.Warn("The file to restore from isn't usable", ex);
            BillActions.ShowError(this, ex.Message);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Warn("The file to restore from couldn't be opened", ex);
            BillActions.ShowError(this, "That file couldn't be opened.\n\n" + ex.Message);
            return;
        }

        var today = _service.Today;
        var saved = File.GetLastWriteTime(dialog.FileName);
        int payments = restored.Bills.Sum(b => b.Payments.Count);
        var message =
            $"Replace your bills and settings with the ones in this file?\n\n" +
            $"{Path.GetFileName(dialog.FileName)}\n" +
            $"Saved {BillText.LongDate(DateOnly.FromDateTime(saved))} at {BillText.Time(TimeOnly.FromDateTime(saved))}: " +
            $"{Count(restored.Bills.Count, "bill")}, {Count(payments, "payment")}.\n\n" +
            $"What's in the app now ({Count(_service.Bills.Count, "bill")}) is saved as a copy in the data folder first, so it isn't lost. " +
            "Window positions and the backup settings on this PC stay as they are.";
        if (restored.Bills.Count == 0) message += "\n\nNote: this file has no bills in it.";
        if (!BillActions.Confirm(this, message, "Restore from file", restored.Bills.Count == 0 ? MessageBoxImage.Warning : MessageBoxImage.Question))
            return;

        if (App.Instance.RestoreData(restored) is { } error)
        {
            BillActions.ShowError(this, error);
            return;
        }

        _saved = true; // the restored theme is already applied
        MessageBox.Show(this, $"Restored {Count(_service.Bills.Count, "bill")} and your settings from {Path.GetFileName(dialog.FileName)}.",
            "Restore from file", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
    }

    private static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n:N0} {word}s";

    private AppTheme SelectedTheme =>
        ThemeBox.SelectedIndex >= 0 ? ThemePalettes.All[ThemeBox.SelectedIndex].Theme : _originalTheme;

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ThemeManager.Apply(SelectedTheme); // live preview
    }

    // ----- Updates -----

    private CancellationTokenSource? _downloading;

    /// <summary>"today at 3:04 PM", "yesterday at …" or "Mon, Dec 8 at …".</summary>
    private string When(DateTime t)
    {
        var day = DateOnly.FromDateTime(t);
        var today = _service.Today;
        string date = day == today ? "today" : day == today.AddDays(-1) ? "yesterday" : BillText.ShortDate(day, today);
        return $"{date} at {BillText.Time(TimeOnly.FromDateTime(t))}";
    }

    /// <summary>The card about the newer release: shown when there is one, with what's new and how it goes in.</summary>
    private void ShowUpdate()
    {
        var app = App.Instance;
        var s = _service.Settings;
        if (app.AvailableUpdate is not { } u || u.Version <= Updates.Current)
        {
            UpdateCard.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateTitle.Text = $"Version {u.VersionText} is available";
        UpdateNotes.Text = Releases.PlainNotes(u.Notes);
        string how = Updates.FileFor(u) is null
            ? "This release has nothing this copy can update with. The release page has its downloads."
            : Updates.UsesInstaller(u)
                ? "Downloads the new installer from GitHub, checks it and runs it (it shows its progress), then Ready Bill Reminder starts again."
                : $"Downloads the new {Releases.ProgramName} from GitHub, checks it, swaps it in and restarts.";
        how += " Your bills and settings are kept.";
        if (u.VersionText == s.UpdateFailed)
            how += " It couldn't be installed last time" + (s.InstallUpdatesAutomatically ? ", and tries again by itself a day later." : ".");
        else if (app.UpdateWaiting)
            how += " It's downloaded already, and goes in by itself the next time the PC is left alone for a few minutes with Ready Bill Reminder's " +
                   "windows closed, or when you exit Ready Bill Reminder.";
        UpdateHow.Text = how;
        SkipUpdateButton.Visibility = app.Skipped(u) ? Visibility.Collapsed : Visibility.Visible;
        UpdateCard.Visibility = Visibility.Visible;
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Text = "Asking GitHub…";
        try
        {
            var u = await App.Instance.CheckForUpdatesAsync(quiet: false);
            UpdateStatusText.Text = u is null ? ""
                : u.Version > Updates.Current ? $"Version {u.VersionText} is available."
                : $"This is the newest version (checked {When(DateTime.Now)}).";
        }
        catch (Exception ex) when (ex is UpdateException or OperationCanceledException or IOException or System.Net.Http.HttpRequestException)
        {
            UpdateStatusText.Text = ex.Message;
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = _downloading is null;
        }
    }

    private void ReleasePage_Click(object sender, RoutedEventArgs e) =>
        MainWindow.OpenUri(App.Instance.AvailableUpdate?.PageUrl is { Length: > 0 } page ? page : AppInfo.ReleasesUrl + "/latest");

    private void SkipUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (App.Instance.AvailableUpdate is not { } u) return;
        _service.Settings.SkipVersion = u.VersionText;
        _service.Save();
        App.Instance.RaiseUpdateChanged();
        UpdateStatusText.Text = $"No more reminders about version {u.VersionText}. It stays here if you change your mind.";
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading is { } running)
        {
            running.Cancel(); // the button says Cancel while downloading
            return;
        }
        if (App.Instance.AvailableUpdate is not { } u) return;
        if (Updates.FileFor(u) is null)
        {
            MainWindow.OpenUri(u.PageUrl is { Length: > 0 } page ? page : AppInfo.ReleasesUrl);
            return;
        }

        var downloading = new CancellationTokenSource();
        _downloading = downloading;
        InstallUpdateButton.Content = "Cancel";
        CheckUpdatesButton.IsEnabled = false;
        UpdateProgress.Value = 0;
        UpdateProgress.Visibility = Visibility.Visible;
        ShowUpdateProblem(null);
        try
        {
            _saved = true; // keep a theme being previewed: the app restarts with what's saved
            string? error = await App.Instance.DownloadAndInstallAsync(u, new Progress<double>(v => UpdateProgress.Value = v), downloading.Token);
            if (error != null) ShowUpdateProblem(error); // otherwise the app is restarting into the new version
        }
        catch (OperationCanceledException)
        {
            ShowUpdateProblem("The download was canceled.");
        }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Installing the update failed", ex);
            ShowUpdateProblem(ex.Message);
        }
        finally
        {
            _saved = false;
            _downloading = null;
            downloading.Dispose();
            if (!App.Instance.IsExiting)
            {
                InstallUpdateButton.Content = "Download and install";
                CheckUpdatesButton.IsEnabled = true;
                UpdateProgress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void ShowUpdateProblem(string? text)
    {
        UpdateProblem.Text = text ?? "";
        UpdateProblem.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RepoLink_Click(object sender, RoutedEventArgs e) => MainWindow.OpenUri(AppInfo.RepoUrl);

    private void ReleasesLink_Click(object sender, RoutedEventArgs e) => MainWindow.OpenUri(AppInfo.ReleasesUrl);

    private void IssuesLink_Click(object sender, RoutedEventArgs e) => MainWindow.OpenUri(AppInfo.IssuesUrl);

    private void WidgetBox_Changed(object sender, RoutedEventArgs e)
    {
        if (WidgetOnTopBox is not null) WidgetOnTopBox.IsEnabled = WidgetBox.IsChecked == true;
        if (WidgetSizeBox is not null) WidgetSizeBox.IsEnabled = WidgetBox.IsChecked == true;
    }

    private void TestReminder_Click(object sender, RoutedEventArgs e) => App.Instance.ShowTestReminder();

    private void TaskbarSettings_Click(object sender, RoutedEventArgs e) => MainWindow.OpenUri("ms-settings:taskbar");

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{App.Instance.DataDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Opening the data folder failed", ex);
        }
    }

    // ----- Logs -----

    private const int LogLinesShown = 500;

    /// <summary>Shows the newest lines of the log, scrolled to the last one.</summary>
    private void ShowLog()
    {
        bool problemsOnly = LogProblemsBox.IsChecked == true;
        var lines = Log.Recent(LogLinesShown, problemsOnly);
        LogBox.Text = lines.Count > 0 ? string.Join(Environment.NewLine, lines)
            : problemsOnly ? "No errors or warnings." : "The log is empty.";
        // Once it's laid out: the page may only just have been opened.
        Dispatcher.BeginInvoke(LogBox.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void LogProblemsBox_Changed(object sender, RoutedEventArgs e) => ShowLog();

    /// <summary>Opens the log's folder with the log selected.</summary>
    private void ShowLogFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string args = File.Exists(Log.FilePath) ? $"/select,\"{Log.FilePath}\"" : $"\"{App.Instance.DataDirectory}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Opening the log's folder failed", ex);
        }
    }

    /// <summary>Asks only where to save the logs, saves them there and says where they are.</summary>
    private void SaveLogs_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save logs",
            FileName = App.LogsFileName,
            DefaultExt = ".txt",
            AddExtension = true,
            Filter = "Text file (*.txt)|*.txt",
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) == true) SaveLogsTo(dialog.FileName);
    }

    internal void SaveLogsTo(string file)
    {
        string? error = App.Instance.SaveLogs(file);
        LogsStatusText.Text = error is null ? $"Logs saved to {file}" : "The logs couldn't be saved: " + error;
        if (error is null) LogsStatusText.ClearValue(TextBlock.ForegroundProperty);
        else LogsStatusText.Foreground = Palette.Get("OverdueFg");
        LogsStatusText.Visibility = Visibility.Visible;
        LogsStatusText.BringIntoView();
        ShowLog();
    }
}

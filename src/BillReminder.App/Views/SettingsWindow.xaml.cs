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

    internal SettingsWindow(BillService service)
    {
        _service = service;
        InitializeComponent();
        _pages = [GeneralPage, RemindersPage, WidgetPage, AnimationPage, BackupPage, AboutPage];
        PageList.SelectedIndex = 0;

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
        StartupBox.IsChecked = s.StartWithWindows;
        CloseToTrayBox.IsChecked = s.CloseToTray;
        WidgetBox.IsChecked = s.ShowDesktopWidget;
        WidgetOnTopBox.IsChecked = s.WidgetOnTop;
        WidgetOnTopBox.IsEnabled = s.ShowDesktopWidget;
        WidgetSizeBox.SelectedIndex = (int)s.WidgetSize;
        WidgetSizeBox.IsEnabled = s.ShowDesktopWidget;
        WidgetUpcomingBox.Maximum = AppSettings.MaxWidgetUpcoming;
        WidgetUpcomingBox.Value = s.WidgetUpcomingCount;
        WidgetUpcomingBox.IsEnabled = s.ShowDesktopWidget;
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

        // About & updates
        VersionText.Text = $"{AppInfo.Name} version {AppInfo.VersionText}";
        RepoLinkText.Text = AppInfo.RepoUrl.Replace("https://", "");
        AutoUpdateBox.IsChecked = s.AutoCheckForUpdates;
        UpdateStatusText.Text = s.LastUpdateCheck is { } last
            ? $"Last checked {BillText.ShortDate(DateOnly.FromDateTime(last), service.Today)} at {BillText.Time(TimeOnly.FromDateTime(last))}."
            : "Not checked yet.";
        if (App.Instance.Updates.Available is { } available) ShowAvailable(available);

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
            s.WidgetUpcomingCount = WidgetUpcomingBox.Value;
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
            if (WidgetSizeBox.SelectedIndex >= 0) s.WidgetSize = (WidgetSize)WidgetSizeBox.SelectedIndex;
            s.DefaultRemindTime = time;
            s.DefaultRemindDaysBefore = DaysBox.Value;
            s.RepeatDailyUntilPaid = RepeatBox.IsChecked == true;
            s.ShowReminderPopup = PopupBox.IsChecked == true;
            s.StartWithWindows = StartupBox.IsChecked == true;
            s.CloseToTray = closeToTray;
        });

        App.Instance.ApplyStartupRegistration();
        App.Instance.CheckRemindersNow();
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
            Log.Info($"Exported {_service.Bills.Count} bill(s) to {dialog.FileName}");
            ShowTransferStatus($"Exported {Count(_service.Bills.Count, "bill")} with their payment history and your settings to {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("Export failed", ex);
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
            BillActions.ShowError(this, ex.Message);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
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

        if (App.Instance.RestoreData(restored, dialog.FileName) is { } error)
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

    // ----- About & updates -----

    private ReleaseInfo? _available;

    private void ShowAvailable(ReleaseInfo release)
    {
        _available = release;
        UpdateStatusText.Text = $"Version {Releases.Normalize(release.Version).ToString(3)} is available. Your bills and settings are kept.";
        InstallUpdateButton.Visibility = release.Installer is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Text = "Checking GitHub for updates…";
        var result = await App.Instance.Updates.CheckAsync();
        CheckUpdatesButton.IsEnabled = true;

        switch (result.Outcome)
        {
            case UpdateCheckOutcome.UpdateAvailable:
                ShowAvailable(result.Release!);
                break;
            case UpdateCheckOutcome.UpToDate:
                UpdateStatusText.Text = $"You have the latest version ({AppInfo.VersionText}).";
                break;
            case UpdateCheckOutcome.NoReleases:
                UpdateStatusText.Text = "No releases have been published on GitHub yet.";
                break;
            default:
                UpdateStatusText.Text = result.Error ?? "The update check failed.";
                break;
        }

        if (result.Outcome != UpdateCheckOutcome.Failed)
        {
            _service.Settings.LastUpdateCheck = DateTime.Now;
            _service.Save();
        }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_available is not { } release) return;
        InstallUpdateButton.IsEnabled = false;
        CheckUpdatesButton.IsEnabled = false;
        var progress = new Progress<double>(p => UpdateStatusText.Text = $"Downloading the update… {p:P0}");
        _saved = true; // keep any theme being previewed
        if (!await App.Instance.InstallUpdateAsync(release, this, progress))
        {
            InstallUpdateButton.IsEnabled = true;
            CheckUpdatesButton.IsEnabled = true;
            _saved = false;
        }
    }

    private void RepoLink_Click(object sender, RoutedEventArgs e) => MainWindow.OpenUri(AppInfo.RepoUrl);

    private void WidgetBox_Changed(object sender, RoutedEventArgs e)
    {
        if (WidgetOnTopBox is not null) WidgetOnTopBox.IsEnabled = WidgetBox.IsChecked == true;
        if (WidgetSizeBox is not null) WidgetSizeBox.IsEnabled = WidgetBox.IsChecked == true;
        if (WidgetUpcomingBox is not null) WidgetUpcomingBox.IsEnabled = WidgetBox.IsChecked == true;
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
}

using System.Diagnostics;
using System.Windows;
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
        DataPathBox.Text = Path.Combine(App.Instance.DataDirectory, JsonDataStore.FileName);

        // About & updates
        VersionText.Text = $"{AppInfo.Name} version {AppInfo.VersionText}";
        RepoLinkText.Text = AppInfo.RepoUrl.Replace("https://", "");
        AutoUpdateBox.IsChecked = s.AutoCheckForUpdates;
        UpdateStatusText.Text = s.LastUpdateCheck is { } last
            ? $"Last checked {BillText.ShortDate(DateOnly.FromDateTime(last), service.Today)} at {BillText.Time(TimeOnly.FromDateTime(last))}."
            : "Not checked yet.";
        if (App.Instance.Updates.Available is { } available) ShowAvailable(available);

        // Don't grow taller than the screen; the settings scroll instead.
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
            ErrorText.Text = "Please enter a default reminder time like 9:00 AM.";
            ErrorText.Visibility = Visibility.Visible;
            TimeBox.Focus();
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
        _saved = true;
        _service.UpdateSettings(s =>
        {
            s.Theme = theme;
            s.ShowDesktopWidget = WidgetBox.IsChecked == true;
            s.WidgetOnTop = WidgetOnTopBox.IsChecked == true;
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
        DialogResult = true;
    }

    private AppTheme SelectedTheme =>
        ThemeBox.SelectedIndex >= 0 ? ThemePalettes.All[ThemeBox.SelectedIndex].Theme : _originalTheme;

    private void ThemeBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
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

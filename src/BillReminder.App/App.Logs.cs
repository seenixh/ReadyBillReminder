using System.Windows;
using BillReminder.App.Services;
using BillReminder.Core;
using WinForms = System.Windows.Forms;

namespace BillReminder.App;

/// <summary>Saving the logs, with what a problem report needs to know about this copy (never the bills themselves).</summary>
public partial class App
{
    private readonly DateTime _startedAt = DateTime.Now;

    internal static string LogsFileName => $"Ready Bill Reminder logs {DateTime.Now:yyyy-MM-dd HHmm}.txt";

    /// <summary>Saves the logs to one text file. Returns why it couldn't, or null when they're saved.</summary>
    internal string? SaveLogs(string path)
    {
        try
        {
            Log.Save(path, AboutThisCopy());
            Log.Info("Logs saved to a file");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            Log.Warn("Saving the logs to a file failed", ex);
            return ex.Message;
        }
    }

    private List<string> AboutThisCopy()
    {
        var s = Service.Settings;
        var bills = Service.Bills;
        static string OnOff(bool on) => on ? "on" : "off";
        static string At(DateTime? t) => t is { } time ? time.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "never";

        var running = DateTime.Now - _startedAt;
        var screens = WinForms.Screen.AllScreens.Select(screen => $"{screen.Bounds.Width}x{screen.Bounds.Height}{(screen.Primary ? " (main)" : "")}");
        double scale = _mainWindow is { } window ? System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX : WinForms.SystemInformation.SmallIconSize.Width / 16.0;
        string startup = !s.StartWithWindows ? "off"
            : IsCustomDataDirectory ? "not for this copy"
            : StartupRegistration.IsDisabledInTaskManager() ? "on, but turned off in Windows' settings" : "on";
        string animation = !s.PlayPaidAnimation ? "off" : $"{s.PaidAnimation}, {s.PaidAnimationSpeed}, {s.PaidAnimationPlace}, sound {OnOff(s.PlayPaidSound)}";
        string widget = !s.ShowDesktopWidget ? "off"
            : $"{s.WidgetSize}, {(s.WidgetOnTop ? "on top" : "behind windows")}, calendar {OnOff(s.WidgetShowCalendar)}, {s.WidgetNextRows} rows of Next 30 days";

        List<string> about =
        [
            $"{AppInfo.Name} {AppInfo.VersionText}, {(Updates.Installed ? "installed" : "portable")}{(IsCustomDataDirectory ? ", with its own data folder" : "")}",
            $"{SystemInfo.Windows}, {SystemInfo.DotNet}",
            $"Running for: {(int)running.TotalDays} days, {running.Hours} hours, {running.Minutes} minutes",
            $"Screens: {string.Join(", ", screens)}; size {scale * 100:0}%",
            $"Bills: {bills.Count} ({bills.Count(b => b.IsHidden)} hidden, {bills.Count(b => b.IsCompleted)} finished), {bills.Sum(b => b.Payments.Count)} payments",
            $"Reminders: at {s.DefaultRemindTime:HH\\:mm}, {s.DefaultRemindDaysBefore} days before, daily until paid {OnOff(s.RepeatDailyUntilPaid)}, pop-up {OnOff(s.ShowReminderPopup)}, tray icon flashing {OnOff(s.FlashTrayIcon)}",
            $"Start with Windows: {startup}; keep running in the tray: {OnOff(s.CloseToTray)}",
            $"Theme: {ThemePalettes.All.First(p => p.Theme == s.Theme).DisplayName}",
            $"Widget: {widget}",
            $"Paid animation: {animation}",
            $"Daily backup: {OnOff(s.ScheduledBackupEnabled)}; last made: {At(s.LastBackupAt)}",
            $"Updates: check {OnOff(s.AutoCheckForUpdates)}, install by themselves {OnOff(s.InstallUpdatesAutomatically)}; last checked: {At(s.LastUpdateCheck)}",
        ];
        if (s.LastBackupError is { } backupError) about.Add($"Last backup failed ({At(s.LastBackupAttemptAt)}): {backupError.ReplaceLineEndings(" ")}");
        if (s.UpdateFailed is { } failed) about.Add($"Update that didn't go in: {failed} ({At(s.UpdateFailedAt)})");
        return about;
    }
}

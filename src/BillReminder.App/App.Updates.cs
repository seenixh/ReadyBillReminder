using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using BillReminder.App.Services;
using BillReminder.App.Views;
using BillReminder.Core;

namespace BillReminder.App;

/// <summary>
/// Updates: a check of GitHub about once a day; a new version installed by itself at a quiet moment or on Exit (when
/// allowed), or announced in the tray and the main window; and, after an installer ran, whether the new version went in.
/// </summary>
public partial class App
{
    /// <summary>A newer release found by a check (null when none, or not checked yet).</summary>
    internal ReleaseInfo? AvailableUpdate { get; private set; }

    /// <summary>Raised when what's known about a new version changes (found, downloaded, skipped, or settings changed).</summary>
    internal event Action? UpdateChanged;

    private readonly DispatcherTimer _updateTimer = new();
    private Version? _announcedUpdate;

    internal void RaiseUpdateChanged() => UpdateChanged?.Invoke();

    /// <summary>The start's part in updates: tidy up after one, tell how the last one went, and start the daily checks.</summary>
    private void StartUpdates(string[] args)
    {
        bool updated = HasArg(args, "--updated");
        bool silently = HasArg(args, "--silent");
        CleanUpAfterUpdate();
        bool notInstalled = CheckLastUpdate(restarted: updated, tell: !updated || silently);
        StartUpdateChecks(soon: notInstalled);

        if (!updated) return;
        if (notInstalled)
        {
            // After a click: the Updates page says why (it's said in the tray after an automatic one).
            if (!silently) Dispatcher.BeginInvoke(() => OpenUpdatesPage(), DispatcherPriority.ApplicationIdle);
        }
        else if (silently)
        {
            Log.Info($"Updated to version {Updates.CurrentText} automatically");
        }
        else
        {
            Log.Info($"Updated to version {Updates.CurrentText}");
            _tray?.ShowBalloon("Updated", $"{AppInfo.Name} is now version {Updates.CurrentText}.", warning: false, OpenUpdatesPage);
        }
    }

    internal void OpenUpdatesPage() => BillActions.OpenSettings(VisibleMainWindow, updates: true);

    /// <summary>The copy an update replaced goes once it has closed, and so do downloads that aren't needed any more.</summary>
    private void CleanUpAfterUpdate()
    {
        _ = Task.Run(Updates.CleanUpDownloads);
        string exe = Environment.ProcessPath ?? "";
        if (exe.Length == 0 || Updates.CleanUp(exe)) return;
        int tries = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (Updates.CleanUp(exe) || ++tries >= 30) timer.Stop();
        };
        timer.Start();
    }

    /// <summary>
    /// After an installer an update started: did the new version go in? The installer starts the app again when it's
    /// done (<paramref name="restarted"/>), whether or not it did, unless it ran as the app was exited; so the old version
    /// finding itself here means it didn't. That's said once per version (<paramref name="tell"/>: in the tray), and it
    /// isn't tried again by itself for a day. True when it didn't go in.
    /// </summary>
    private bool CheckLastUpdate(bool restarted, bool tell)
    {
        var s = Service.Settings;
        string? before = s.UpdateInstalling, failedBefore = s.UpdateFailed;
        var outcome = UpdateRecord.AfterStart(s, Updates.Current, restarted, Updates.InstallerRunning, DateTime.Now,
                                              out var wanted, out bool toldBefore);
        if (s.UpdateInstalling != before || s.UpdateFailed != failedBefore) Service.Save();
        if (outcome == UpdateRecord.Outcome.Installed) Log.Info($"Update {Releases.Text(wanted!)} installed");
        if (outcome != UpdateRecord.Outcome.NotInstalled) return false;

        string text = Releases.Text(wanted!);
        Log.Warn($"Update {text} didn't go in; the installer's log is in {Updates.Folder}");
        if (tell && !toldBefore)
            _tray?.ShowBalloon("Not updated", $"{AppInfo.Name} {text} couldn't be installed, so you still have {Updates.CurrentText}. " +
                                              "It tries again tomorrow. Click to install it now.", warning: true, OpenUpdatesPage);
        return true;
    }

    /// <summary>True for the version that didn't go in by itself less than a day ago (it isn't tried again by itself yet).</summary>
    internal bool RecentlyFailed(ReleaseInfo u) => UpdateRecord.RecentlyFailed(Service.Settings, u.Version, DateTime.Now);

    internal bool Skipped(ReleaseInfo u) => UpdateRecord.Skipped(Service.Settings, u.Version);

    /// <summary>True when a new version goes in by itself (so it isn't announced): allowed, not skipped, not failing.</summary>
    internal bool GoesInByItself(ReleaseInfo u)
    {
        var s = Service.Settings;
        return s.AutoCheckForUpdates && s.InstallUpdatesAutomatically && !Skipped(u) && !RecentlyFailed(u) && Updates.FileFor(u) != null;
    }

    /// <summary>
    /// Checks GitHub about once a day (if allowed), quietly. Something new is installed with nothing shown (if allowed),
    /// otherwise the tray and the main window say so. <paramref name="soon"/>: the first check doesn't wait for a day to
    /// pass (so the Updates page has the version that didn't go in).
    /// </summary>
    private void StartUpdateChecks(bool soon)
    {
        _updateTimer.Interval = TimeSpan.FromSeconds(Updates.Quick ? 3 : 20);
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(3);
            if (_exiting || !Service.Settings.AutoCheckForUpdates) return;
            bool now = soon;
            soon = false;
            if (!now && !Updates.Quick && Service.Settings.LastUpdateCheck is { } last && DateTime.Now - last < TimeSpan.FromHours(20)) return;
            await CheckForUpdatesAsync(quiet: true);
        };
        _updateTimer.Start();
    }

    /// <summary>Asks GitHub for the newest release. Returns it (newer or not); quiet checks swallow errors.</summary>
    internal async Task<ReleaseInfo?> CheckForUpdatesAsync(bool quiet)
    {
        try
        {
            var u = await Updates.LatestAsync();
            Service.Settings.LastUpdateCheck = DateTime.Now;
            Service.Save();
            if (u.Version > Updates.Current)
            {
                AvailableUpdate = u;
                if (quiet && !Skipped(u) && !RecentlyFailed(u)) // one that didn't go in was said already
                {
                    if (GoesInByItself(u)) _ = DownloadSilentlyAsync(u);
                    else TellAboutUpdate(u);
                }
            }
            else
            {
                AvailableUpdate = null;
            }
            UpdateChanged?.Invoke();
            if (Updates.TestAction?.Split(':', 2) is [("render" or "logs" or "reminders") and var page, var picture] && !_rendered
                && !File.Exists(picture)) // the first copy's picture stays (a restarted one inherits the action)
            {
                _rendered = true;
                RenderPage(picture, page);
            }
            if (Updates.TestAction == "crash")
                new Thread(() => throw new InvalidOperationException($"Test crash of {Environment.UserName} in {DataDirectory}\\Private\\x.json")).Start();
            if (Updates.TestAction == "install" && AvailableUpdate is { } click && !_testInstalling)
            {
                _testInstalling = true; // as if Download and install were clicked
                Log.Info("Test: " + (await DownloadAndInstallAsync(click, null, CancellationToken.None) ?? "installing"));
            }
            return u;
        }
        catch (Exception ex) when (ex is UpdateException or OperationCanceledException or IOException or System.Net.Http.HttpRequestException)
        {
            Log.Warn("Update check failed", ex);
            if (!quiet) throw;
            return null;
        }
    }

    /// <summary>Says once per version (in the tray) that there's a new one; the main window shows a bar too.</summary>
    private void TellAboutUpdate(ReleaseInfo u)
    {
        if (_announcedUpdate == u.Version) return;
        _announcedUpdate = u.Version;
        _tray?.ShowBalloon($"Update available: {AppInfo.Name} {u.VersionText}",
            $"You have {Updates.CurrentText}. Click to see what's new and install it. Your bills and settings are kept.",
            warning: false, OpenUpdatesPage);
    }

    // ----- Updates that install themselves, with nothing shown -----

    private string? _silentFile;        // downloaded and checked, waiting for a quiet moment
    private Version? _silentVersion;
    private bool _silentDownloading;
    private DispatcherTimer? _silentTimer;

    /// <summary>True while an update is downloaded and waiting to go in at a quiet moment.</summary>
    internal bool UpdateWaiting => _silentFile != null;

    /// <summary>Downloads and checks the new version in the background, then waits for a quiet moment to put it in.</summary>
    private async Task DownloadSilentlyAsync(ReleaseInfo u)
    {
        if (_silentDownloading || (_silentFile != null && _silentVersion == u.Version)) return;
        _silentDownloading = true;
        try
        {
            string file = await Updates.DownloadAsync(u, null, CancellationToken.None);
            if (_silentFile != null && !string.Equals(_silentFile, file, StringComparison.OrdinalIgnoreCase))
                TryDelete(_silentFile); // an older one still waiting
            _silentFile = file;
            _silentVersion = u.Version;
            Log.Info($"Update {u.VersionText} downloaded; it goes in at a quiet moment");
            UpdateChanged?.Invoke();
            if (Updates.TestAction == "exit")
            {
                _ = Dispatcher.BeginInvoke(ExitByUser);
                return;
            }
            if (_silentTimer == null)
            {
                _silentTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Updates.Quick ? 2 : 60) };
                _silentTimer.Tick += (_, _) => InstallIfQuiet();
            }
            _silentTimer.Start();
        }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Warn("Downloading the update failed", ex); // tried again at the next check
        }
        finally
        {
            _silentDownloading = false;
        }
    }

    /// <summary>
    /// A quiet moment: no window of the app open but the desktop widget (no main window, pop-up, dialog or message), no
    /// backup being made, and nobody at the keyboard or mouse for a few minutes. Restarting then loses nothing: the app
    /// comes back in the tray, with the widget, and a reminder due meanwhile shows as it starts.
    /// </summary>
    private bool QuietMoment() =>
        !_exiting && !_backupRunning && _popup is null && !BillActions.IsDialogOpen
        && !Windows.OfType<Window>().Any(w => w.IsVisible && w is not DesktopWidget)
        && !Idle.MessageBoxOpen()
        && Idle.Time() >= TimeSpan.FromSeconds(Updates.Quick ? 5 : 180);

    private void InstallIfQuiet()
    {
        if (_silentFile is not { } file) { _silentTimer?.Stop(); return; }
        // Turned off meanwhile: it waits (and goes in by itself again if they're turned back on).
        var s = Service.Settings;
        if (!s.InstallUpdatesAutomatically || !s.AutoCheckForUpdates || !QuietMoment()) return;
        _silentTimer?.Stop();
        _silentFile = null;
        string? error = ApplyUpdate(file, silently: true); // on success the app closes; the new version starts
        if (error == null) return;
        // It can't go in by itself (the installer can't be started, the folder can't be written to): it's offered
        // the usual way, and tried by itself again a day later.
        Log.Warn("Automatic update: " + error);
        NotInstalled(_silentVersion);
        TryDelete(file);
        UpdateChanged?.Invoke();
        if (AvailableUpdate is { } u) TellAboutUpdate(u);
    }

    private void NotInstalled(Version? v)
    {
        if (v == null) return;
        UpdateRecord.Failed(Service.Settings, v, DateTime.Now);
        Service.Save();
    }

    /// <summary>
    /// Downloads the new version (or uses the one already waiting) and puts it in, after a click. Returns what went wrong,
    /// or null (and the app restarts into the new version). Throws <see cref="UpdateException"/> or
    /// <see cref="OperationCanceledException"/> while downloading.
    /// </summary>
    internal async Task<string?> DownloadAndInstallAsync(ReleaseInfo u, IProgress<double>? progress, CancellationToken ct)
    {
        string file = _silentFile is { } waiting && _silentVersion == u.Version && File.Exists(waiting)
            ? waiting
            : await Updates.DownloadAsync(u, progress, ct);
        ct.ThrowIfCancellationRequested();
        string? error = ApplyUpdate(file, silently: false);
        if (error != null) Log.Warn("Update after a click: " + error);
        return error;
    }

    /// <summary>
    /// Puts a downloaded, checked update in and restarts into it: an installer is started (it waits for the app to
    /// close, then starts the new version), or the program is swapped in and started. Returns what went wrong, or null
    /// (and the app exits). <paramref name="silently"/>: nothing is shown, and the new version starts in the tray;
    /// otherwise the installer shows its progress.
    /// </summary>
    internal string? ApplyUpdate(string downloaded, bool silently)
    {
        string exe = Environment.ProcessPath ?? "";
        if (exe.Length == 0 || StartupRegistration.ExecutablePath is null) return "This copy's location couldn't be found.";
        if (Updates.IsInstaller(downloaded))
        {
            if (StartInstaller(downloaded, silently ? "auto" : "click") is { } error) return error;
        }
        else
        {
            if (Updates.Install(downloaded, exe) is { } problem) return problem;
            try
            {
                Process.Start(new ProcessStartInfo(exe, RestartArgs(silently)) { UseShellExecute = false });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                Updates.Restore(exe);
                return "The new version couldn't be started (" + ex.Message + "), so nothing was changed.";
            }
        }
        if (_silentFile != null && !string.Equals(_silentFile, downloaded, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(_silentFile); // one waiting for a quiet moment isn't needed now
            _silentFile = null;
        }
        _silentTimer?.Stop();
        ExitApp();
        return null;
    }

    /// <summary>How a swapped-in program is started: after this copy closes, the way an installer would start it.</summary>
    private string RestartArgs(bool silently)
    {
        string args = silently ? "--restart --updated --silent --tray" : "--restart --updated";
        if (IsCustomDataDirectory) args += $" --data-dir \"{DataDirectory.TrimEnd('\\')}\"";
        return args;
    }

    /// <summary>
    /// Starts a downloaded installer (see <see cref="Updates.RunInstaller"/>), noting which version it's for so the next
    /// start can tell whether it went in. Null once it has started, otherwise what went wrong.
    /// </summary>
    private string? StartInstaller(string setup, string mode)
    {
        var s = Service.Settings;
        UpdateRecord.Starting(s, Updates.VersionOf(setup));
        try
        {
            s.UpdateInstallerPid = Updates.RunInstaller(setup, mode, IsCustomDataDirectory ? DataDirectory : null);
        }
        catch (Exception ex) when (ex is UpdateException or System.ComponentModel.Win32Exception or IOException)
        {
            Log.Error("Starting the installer failed", ex);
            s.UpdateInstalling = null;
            s.UpdateInstallerPid = 0;
            return "The installer couldn't be started (" + ex.Message + ").";
        }
        finally
        {
            Service.Save();
        }
        Log.Info($"Installer for {s.UpdateInstalling} started ({mode})");
        return null;
    }

    /// <summary>
    /// Exiting by choice, with an update downloaded and waiting for a quiet moment: it goes in now, with nothing shown,
    /// and the app isn't started again (the next start is the new version).
    /// </summary>
    private void InstallOnExit()
    {
        if (_silentFile is not { } file) return;
        var s = Service.Settings;
        if (!s.InstallUpdatesAutomatically || !s.AutoCheckForUpdates) return;
        _silentFile = null;
        _silentTimer?.Stop();
        string? error;
        if (Updates.IsInstaller(file))
        {
            error = StartInstaller(file, "exit");
        }
        else
        {
            string exe = Environment.ProcessPath ?? "";
            error = exe.Length == 0 ? "this copy's location couldn't be found" : Updates.Install(file, exe);
        }
        if (error == null) Log.Info($"Update {Releases.Text(_silentVersion!)} goes in as the app closes");
        else
        {
            Log.Warn("Update on exit: " + error);
            NotInstalled(_silentVersion);
        }
    }

    private bool _rendered, _testInstalling;

    /// <summary>
    /// Test aid: draws a Settings page to a PNG: the Updates page ("render"), the Reminders page ("reminders") or the Logs
    /// page after logs were saved there ("logs"). All of it is drawn, scrolled or not, with its window off screen and
    /// never activated; the window as it looks goes in a second picture (-window.png).
    /// </summary>
    private void RenderPage(string file, string which)
    {
        var window = new SettingsWindow(Service, openUpdates: which == "render")
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -30000,
            Top = -30000,
        };
        window.Show();
        if (which == "reminders") window.ShowRemindersPage();
        if (which == "logs")
        {
            window.ShowLogsPage();
            window.SaveLogsTo(Path.ChangeExtension(file, ".txt"));
        }
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                Draw(which switch { "logs" => window.LogsPage, "reminders" => window.RemindersPage, _ => window.UpdatesPage }, new Point(28, 20), file);
                Draw((FrameworkElement)window.Content, new Point(0, 0), Path.ChangeExtension(file, null) + "-window.png");
                Log.Info("Test: page drawn to " + file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Error("Test: drawing the page failed", ex);
            }
            finally
            {
                window.Close();
            }
        }, DispatcherPriority.ApplicationIdle);

        void Draw(FrameworkElement what, Point margin, string to)
        {
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
            var size = new Size(what.ActualWidth + 2 * margin.X, what.ActualHeight + 2 * margin.Y);
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(window.Background, null, new Rect(size));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(what) { Stretch = System.Windows.Media.Stretch.None },
                                 null, new Rect(margin.X, margin.Y, what.ActualWidth, what.ActualHeight));
            }
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)(size.Width * dpi.DpiScaleX), (int)(size.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
                System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(to);
            png.Save(stream);
        }
    }

    private static bool HasArg(string[] args, string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for the next clean-up */ }
    }
}

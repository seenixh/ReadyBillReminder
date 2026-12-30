using System.Windows.Threading;
using BillReminder.Core;
using Microsoft.Win32;

namespace BillReminder.App.Services;

/// <summary>
/// Checks reminders against the wall clock every 15 seconds, and immediately after the PC wakes from
/// sleep, the clock or time zone changes, or the user unlocks the PC. Because every check simply asks
/// "what should be showing right now?", nothing is lost if a timer is delayed or the PC was asleep.
/// </summary>
internal sealed class ReminderScheduler : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(15);

    private readonly BillService _service;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _again;
    private readonly HashSet<string> _soonReasons = [];
    private bool _started;
    private bool _disposed;

    public ReminderScheduler(BillService service, Dispatcher dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = CheckInterval };
        _timer.Tick += (_, _) => CheckNow();
        _again = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(10) };
        _again.Tick += (_, _) =>
        {
            _again.Stop();
            _soonReasons.Clear();
            CheckNow();
        };
    }

    /// <summary>Raised on the UI thread after every check, with any reminders that are due to be shown now.</summary>
    public event Action<List<ReminderNotice>>? Checked;

    public void Start()
    {
        if (_started) return;
        _started = true;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _timer.Start();
        CheckNow();
    }

    public void CheckNow()
    {
        if (_disposed) return;

        List<ReminderNotice> notices;
        try
        {
            notices = _service.CheckReminders();
        }
        catch (Exception ex)
        {
            Log.Error("Reminder check failed", ex);
            return;
        }

        try
        {
            Checked?.Invoke(notices);
        }
        catch (Exception ex)
        {
            Log.Error("Showing reminders failed", ex);
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) CheckSoon("resumed from sleep");
    }

    private void OnTimeChanged(object? sender, EventArgs e)
    {
        TimeZoneInfo.ClearCachedData(); // pick up a new time zone
        CheckSoon("clock changed");
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon
            or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
        {
            CheckSoon("session unlocked");
        }
    }

    /// <summary>
    /// Checks now, and once more ten seconds after the last call in case the clock is still being synced. Windows says
    /// "clock changed" several times in a row as the PC wakes: each reason is logged once until that second check.
    /// </summary>
    private void CheckSoon(string reason)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            if (_soonReasons.Add(reason)) Log.Info($"Checking reminders: {reason}");
            CheckNow();
            _again.Stop();
            _again.Start();
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _again.Stop();
        if (_started)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }
    }
}

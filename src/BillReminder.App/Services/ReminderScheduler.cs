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
    private bool _started;
    private bool _disposed;

    public ReminderScheduler(BillService service, Dispatcher dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = CheckInterval };
        _timer.Tick += (_, _) => CheckNow();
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

    /// <summary>Checks now, and again a few seconds later in case the clock is still being synced.</summary>
    private void CheckSoon(string reason)
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            Log.Info($"Checking reminders: {reason}");
            CheckNow();

            var again = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(10) };
            again.Tick += (_, _) =>
            {
                again.Stop();
                CheckNow();
            };
            again.Start();
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        if (_started)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }
    }
}

namespace BillReminder.App.Services;

/// <summary>
/// Makes sure only one copy of the app runs (two copies would double every reminder and fight over the
/// data file). Launching it again just brings the running copy's window forward.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent, RegisteredWaitHandle registration)
    {
        _mutex = mutex;
        _showEvent = showEvent;
        _registration = registration;
    }

    /// <summary>Returns null (after asking the running copy to show itself) if another copy is running.</summary>
    public static SingleInstance? TryAcquire(string id, Action onShowRequested)
    {
        var mutex = new Mutex(initiallyOwned: true, $@"Local\{id}.instance", out bool createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            try
            {
                using var existing = EventWaitHandle.OpenExisting($@"Local\{id}.show");
                existing.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // The other copy is still starting up; it will show itself.
            }
            return null;
        }

        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{id}.show");
        var registration = ThreadPool.RegisterWaitForSingleObject(
            showEvent, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
        return new SingleInstance(mutex, showEvent, registration);
    }

    public void Dispose()
    {
        _registration.Unregister(null);
        _showEvent.Dispose();
        _mutex.Dispose();
    }
}

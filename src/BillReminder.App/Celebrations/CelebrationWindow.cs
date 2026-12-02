using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BillReminder.App.Services;
using BillReminder.Core;

namespace BillReminder.App.Celebrations;

/// <summary>Plays the paid animations.</summary>
internal static class CelebrationPlayer
{
    private static readonly Random Random = new();
    private static CelebrationWindow? _playing;

    /// <summary>
    /// Plays an animation over the screen that <paramref name="anchor"/> (the window where the bill was marked paid,
    /// in screen pixels) is on, centred on it. Without an anchor it plays on the main screen. A new animation
    /// replaces one that's still running. Never throws: a failed animation must not get in the way of the payment.
    /// </summary>
    public static void Play(PaidAnimation kind, Int32Rect? anchor, string? caption)
    {
        try
        {
            _playing?.Stop();
            var window = new CelebrationWindow(Celebration.Resolve(kind, Random), anchor, caption, Random.Next());
            window.Closed += (sender, _) =>
            {
                if (ReferenceEquals(_playing, sender)) _playing = null;
            };
            _playing = window;
            window.Show();
        }
        catch (Exception ex)
        {
            Log.Error("Playing the paid animation failed", ex);
        }
    }

    /// <summary>A window's position on screen in physical pixels, or null if it isn't open.</summary>
    public static Int32Rect? ScreenBoundsOf(Window? window)
    {
        if (window is null) return null;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0 || !CelebrationNative.GetWindowRect(hwnd, out var r) || r.Width <= 0 || r.Height <= 0) return null;
        return new Int32Rect(r.Left, r.Top, r.Width, r.Height);
    }
}

/// <summary>
/// A transparent, click-through window covering the work area of one screen, on top of everything, that draws a
/// <see cref="Celebration"/> frame by frame and closes itself when it's done. It never takes focus.
/// </summary>
internal sealed class CelebrationWindow : Window
{
    private readonly PaidAnimation _kind;
    private readonly Int32Rect? _anchor;
    private readonly string? _caption;
    private readonly int _seed;
    private readonly Surface _surface = new();
    private readonly CelebrationNative.RECT _work;
    private readonly Stopwatch _clock = new();
    private Celebration? _celebration;
    private TimeSpan _lastFrame = TimeSpan.MinValue;
    private DispatcherTimer? _failsafe;
    private int _frames;
    private bool _stopped;

    public CelebrationWindow(PaidAnimation kind, Int32Rect? anchor, string? caption, int seed)
    {
        _kind = kind;
        _anchor = anchor;
        _caption = caption;
        _seed = seed;
        _work = CelebrationNative.WorkAreaFor(anchor);

        Title = "Ready Bill Reminder celebration";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = 10;
        Height = 10;
        Content = _surface;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            long style = CelebrationNative.GetWindowLongPtr(hwnd, CelebrationNative.GWL_EXSTYLE);
            style |= CelebrationNative.WS_EX_TRANSPARENT | CelebrationNative.WS_EX_TOOLWINDOW
                     | CelebrationNative.WS_EX_NOACTIVATE | CelebrationNative.WS_EX_LAYERED;
            CelebrationNative.SetWindowLongPtr(hwnd, CelebrationNative.GWL_EXSTYLE, (nint)style);
            PlaceOnScreen(hwnd);
        };
        Loaded += (_, _) => Start();
    }

    private void PlaceOnScreen(nint hwnd) =>
        CelebrationNative.SetWindowPos(hwnd, CelebrationNative.HWND_TOPMOST, _work.Left, _work.Top, _work.Width, _work.Height,
            CelebrationNative.SWP_NOACTIVATE);

    private void Start()
    {
        // Place it again: moving to a screen with a different scaling can resize the window on the way.
        var hwnd = new WindowInteropHelper(this).Handle;
        PlaceOnScreen(hwnd);

        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var size = fromDevice.Transform(new Vector(_work.Width, _work.Height));
        var center = _anchor is { } a
            ? new Point(a.X + a.Width / 2.0, a.Y + a.Height / 2.0)
            : new Point(_work.Left + _work.Width / 2.0, _work.Top + _work.Height / 2.0);
        var focus = fromDevice.Transform(new Point(center.X - _work.Left, center.Y - _work.Top));
        focus = new Point(Math.Clamp(focus.X, 0, size.X), Math.Clamp(focus.Y, 0, size.Y));

        _celebration = Celebration.Create(_kind, new Size(size.X, size.Y), focus, _caption, _seed);
        _surface.Celebration = _celebration;
        _clock.Start();
        CompositionTarget.Rendering += OnRendering;

        // Whatever happens, never leave an overlay behind.
        _failsafe = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_celebration.Duration + 4) };
        _failsafe.Tick += (_, _) => Stop();
        _failsafe.Start();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_stopped || _celebration is null) return;
        var now = e is RenderingEventArgs r ? r.RenderingTime : _clock.Elapsed;
        if (now == _lastFrame) return; // Rendering can be raised more than once per frame
        double dt = _lastFrame == TimeSpan.MinValue ? 1 / 60.0 : (now - _lastFrame).TotalSeconds;
        _lastFrame = now;

        try
        {
            _celebration.Advance(Math.Clamp(dt, 0, 0.05));
            _frames++;
            if (_celebration.IsFinished)
            {
                Stop();
                return;
            }
            _surface.InvalidateVisual();
        }
        catch (Exception ex)
        {
            Log.Error("The paid animation stopped", ex);
            Stop();
        }
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        CompositionTarget.Rendering -= OnRendering;
        _failsafe?.Stop();
        double seconds = _clock.Elapsed.TotalSeconds;
        if (seconds > 0.5) Log.Info($"Paid animation {_kind}: {_frames} frames in {seconds:0.0} s ({_frames / seconds:0} fps)");
        Close();
    }

    private sealed class Surface : FrameworkElement
    {
        public Celebration? Celebration { get; set; }

        protected override void OnRender(DrawingContext dc) => Celebration?.Draw(dc);
    }
}

internal static class CelebrationNative
{
    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TRANSPARENT = 0x20;
    public const long WS_EX_TOOLWINDOW = 0x80;
    public const long WS_EX_LAYERED = 0x80000;
    public const long WS_EX_NOACTIVATE = 0x08000000;
    public const uint SWP_NOACTIVATE = 0x0010;
    public static readonly nint HWND_TOPMOST = -1;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>The work area (screen minus taskbar) of the screen the anchor is on, or of the main screen.</summary>
    public static RECT WorkAreaFor(Int32Rect? anchor)
    {
        var rect = anchor is { } a ? new RECT { Left = a.X, Top = a.Y, Right = a.X + a.Width, Bottom = a.Y + a.Height } : default;
        var monitor = MonitorFromRect(ref rect, anchor is null ? 1u /* primary */ : 2u /* nearest */);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor != 0 && GetMonitorInfo(monitor, ref info) && info.rcWork.Width > 0) return info.rcWork;
        return new RECT { Right = (int)SystemParameters.PrimaryScreenWidth, Bottom = (int)SystemParameters.PrimaryScreenHeight };
    }
}

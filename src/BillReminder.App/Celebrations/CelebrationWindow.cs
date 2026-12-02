using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BillReminder.App.Services;
using BillReminder.Core;

namespace BillReminder.App.Celebrations;

/// <summary>A window with a card-like area of its own (the widget, the reminder pop-up) that an animation can play inside.</summary>
internal interface ICelebrationHost
{
    FrameworkElement CelebrationArea { get; }

    /// <summary>The area's rounded corners, in screen units (after any scaling of the window).</summary>
    double CelebrationCornerRadius { get; }
}

/// <summary>Plays the paid animations.</summary>
internal static class CelebrationPlayer
{
    private static readonly Random Random = new();
    private static CelebrationWindow? _playing;

    /// <summary>
    /// Plays an animation on <paramref name="stage"/>. A new animation replaces one that's still running.
    /// Never throws: a failed animation must not get in the way of the payment.
    /// </summary>
    public static void Play(PaidAnimation kind, AnimationSpeed speed, bool sound, CelebrationStage stage, string? caption)
    {
        try
        {
            _playing?.Stop(cutSound: true);
            var window = new CelebrationWindow(Celebration.Resolve(kind, Random), speed, sound, stage, caption, Random.Next());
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

    /// <summary>
    /// After a bill is marked paid: plays the animation chosen in Settings, if it's turned on. "Inside the app"
    /// uses the first of <paramref name="windows"/> that's showing; if none is, the spot where the Mark paid
    /// window was (<paramref name="dialog"/>).
    /// </summary>
    public static void PlayForPayment(AppSettings settings, Int32Rect? dialog, string caption, params Window?[] windows)
    {
        if (!settings.PlayPaidAnimation) return;
        var stage = settings.PaidAnimationPlace == AnimationPlace.InsideWindow
            ? windows.Select(CelebrationStage.Inside).FirstOrDefault(s => s is not null) ?? CelebrationStage.InsideRect(dialog)
            : null;
        Play(settings.PaidAnimation, settings.PaidAnimationSpeed, settings.PlayPaidSound, stage ?? CelebrationStage.FullScreen(dialog), caption);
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

/// <summary>Where an animation plays: a rectangle of the screen (in physical pixels) and the window it belongs to, if any.</summary>
internal sealed class CelebrationStage
{
    private const double WindowCornerRadius = 8; // Windows 11 rounds window corners

    private CelebrationStage(CelebrationNative.RECT bounds, Point? focus, Window? owner, double cornerRadius, bool topmost, string description)
    {
        Bounds = bounds;
        Focus = focus;
        Owner = owner;
        CornerRadius = cornerRadius;
        Topmost = topmost;
        Description = description;
    }

    public CelebrationNative.RECT Bounds { get; }

    /// <summary>Where the bill was paid, in screen pixels, for the animations that play in one spot. Null: the middle.</summary>
    public Point? Focus { get; }

    /// <summary>The window the animation is confined to. It stays just above that window instead of above everything.</summary>
    public Window? Owner { get; }

    /// <summary>Rounded corners to clip to, in device-independent pixels.</summary>
    public double CornerRadius { get; }

    public bool Topmost { get; }

    public string Description { get; }

    /// <summary>The work area of the screen <paramref name="anchor"/> is on (the main screen without one), centred on the anchor.</summary>
    public static CelebrationStage FullScreen(Int32Rect? anchor)
    {
        var focus = anchor is { } a ? new Point(a.X + a.Width / 2.0, a.Y + a.Height / 2.0) : (Point?)null;
        return new(CelebrationNative.WorkAreaFor(anchor), focus, null, 0, true, "full screen");
    }

    /// <summary>Just the part of the screen a window covers (its card, for the widget and pop-up), or null if it isn't showing.</summary>
    public static CelebrationStage? Inside(Window? window)
    {
        if (window is null || !window.IsVisible || window.WindowState == WindowState.Minimized) return null;
        var (area, radius) = window is ICelebrationHost host
            ? (host.CelebrationArea, host.CelebrationCornerRadius)
            : (VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null, WindowCornerRadius);
        if (area is null || !area.IsVisible || area.ActualWidth < 40 || area.ActualHeight < 40 || PresentationSource.FromVisual(area) is null)
            return null;

        var a = area.PointToScreen(new Point(0, 0));
        var b = area.PointToScreen(new Point(area.ActualWidth, area.ActualHeight));
        var bounds = new CelebrationNative.RECT
        {
            Left = (int)Math.Round(Math.Min(a.X, b.X)),
            Top = (int)Math.Round(Math.Min(a.Y, b.Y)),
            Right = (int)Math.Round(Math.Max(a.X, b.X)),
            Bottom = (int)Math.Round(Math.Max(a.Y, b.Y)),
        };
        return new(bounds, null, window, radius, window.Topmost, $"inside {window.GetType().Name}");
    }

    /// <summary>A spot on screen that no window covers any more, such as where the Mark paid window was.</summary>
    public static CelebrationStage? InsideRect(Int32Rect? rect)
    {
        if (rect is not { Width: >= 40, Height: >= 40 } r) return null;
        var bounds = new CelebrationNative.RECT { Left = r.X, Top = r.Y, Right = r.X + r.Width, Bottom = r.Y + r.Height };
        return new(bounds, null, null, WindowCornerRadius, true, "where the dialog was");
    }
}

/// <summary>Plays a celebration's sound, made in code, without blocking.</summary>
internal static class CelebrationSound
{
    private const uint SndAsync = 0x0001, SndNoDefault = 0x0002, SndMemory = 0x0004;
    private static GCHandle _playing;

    /// <summary>Plays a WAV made by <see cref="SoundSynth"/>, replacing any sound still playing.</summary>
    public static void Play(byte[] wav)
    {
        try
        {
            Stop();
            if (wav.Length <= 44) return;
            // Windows reads the sound from this memory while it plays, so it stays pinned until the next one.
            _playing = GCHandle.Alloc(wav, GCHandleType.Pinned);
            if (!PlaySound(_playing.AddrOfPinnedObject(), 0, SndAsync | SndNoDefault | SndMemory))
                Log.Info("The paid animation's sound couldn't be played (is a sound device connected?)");
        }
        catch (Exception ex)
        {
            Log.Error("Playing the paid animation's sound failed", ex);
        }
    }

    public static void Stop()
    {
        try
        {
            PlaySound(0, 0, 0); // stops the sound before its memory is let go
        }
        catch (Exception ex)
        {
            Log.Error("Stopping the paid animation's sound failed", ex);
        }
        if (_playing.IsAllocated) _playing.Free();
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    private static extern bool PlaySound(nint sound, nint module, uint flags);
}

/// <summary>
/// A transparent, click-through window over the stage (a screen's work area, or one window) that draws a
/// <see cref="Celebration"/> frame by frame and closes itself when it's done. It never takes focus.
/// </summary>
internal sealed class CelebrationWindow : Window
{
    private readonly PaidAnimation _kind;
    private readonly AnimationSpeed _speedSetting;
    private readonly double _speed;
    private readonly bool _sound;
    private readonly CelebrationStage _stage;
    private readonly string? _caption;
    private readonly int _seed;
    private readonly Surface _surface = new();
    private readonly Stopwatch _clock = new();
    private Celebration? _celebration;
    private TimeSpan _lastFrame = TimeSpan.MinValue;
    private DispatcherTimer? _failsafe;
    private int _frames;
    private bool _stopped;

    public CelebrationWindow(PaidAnimation kind, AnimationSpeed speed, bool sound, CelebrationStage stage, string? caption, int seed)
    {
        _kind = kind;
        _speedSetting = speed;
        _speed = speed.Factor();
        _sound = sound;
        _stage = stage;
        _caption = caption;
        _seed = seed;

        Title = "Ready Bill Reminder celebration";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = stage.Topmost;
        if (stage.Owner is { IsVisible: true } owner) Owner = owner; // closes with it, and stays just above it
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
        Closed += (_, _) => Halt(); // also when its owner closes first
    }

    private void PlaceOnScreen(nint hwnd)
    {
        var b = _stage.Bounds;
        CelebrationNative.SetWindowPos(hwnd, InsertAfter(), b.Left, b.Top, b.Width, b.Height, CelebrationNative.SWP_NOACTIVATE);
    }

    /// <summary>On top of everything for the full screen; otherwise right above the window it belongs to, so apps in front of that window stay in front.</summary>
    private nint InsertAfter()
    {
        if (Topmost) return CelebrationNative.HWND_TOPMOST;
        if (Owner is null) return CelebrationNative.HWND_TOP;
        var ownerHwnd = new WindowInteropHelper(Owner).Handle;
        var self = new WindowInteropHelper(this).Handle;
        var above = CelebrationNative.GetWindow(ownerHwnd, CelebrationNative.GW_HWNDPREV);
        if (above == 0 || above == self) return CelebrationNative.HWND_TOP;
        bool aboveIsTopmost = (CelebrationNative.GetWindowLongPtr(above, CelebrationNative.GWL_EXSTYLE) & CelebrationNative.WS_EX_TOPMOST) != 0;
        return aboveIsTopmost ? CelebrationNative.HWND_TOP : above;
    }

    private void Start()
    {
        // Place it again: moving to a screen with a different scaling can resize the window on the way.
        var hwnd = new WindowInteropHelper(this).Handle;
        PlaceOnScreen(hwnd);

        var b = _stage.Bounds;
        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var size = fromDevice.Transform(new Vector(b.Width, b.Height));
        var center = _stage.Focus ?? new Point(b.Left + b.Width / 2.0, b.Top + b.Height / 2.0);
        var focus = fromDevice.Transform(new Point(center.X - b.Left, center.Y - b.Top));
        focus = new Point(Math.Clamp(focus.X, 0, size.X), Math.Clamp(focus.Y, 0, size.Y));
        if (_stage.CornerRadius > 0)
            _surface.Clip = new RectangleGeometry(new Rect(0, 0, size.X, size.Y), _stage.CornerRadius, _stage.CornerRadius);

        _celebration = Celebration.Create(_kind, new Size(size.X, size.Y), focus, _caption, _seed);
        _surface.Celebration = _celebration;

        // Whatever happens, never leave an overlay behind.
        _failsafe = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_celebration.Duration / _speed + 4) };
        _failsafe.Tick += (_, _) => Stop(cutSound: true);
        _failsafe.Start();

        if (_sound) _ = RunWithSoundAsync(_celebration.SoundCues().ToList());
        else Run();
    }

    private void Run()
    {
        if (_stopped) return;
        _clock.Start();
        CompositionTarget.Rendering += OnRendering;
    }

    /// <summary>Makes the sound away from the UI thread (it takes a moment), then starts it and the animation together.</summary>
    private async Task RunWithSoundAsync(List<SoundCue> cues)
    {
        byte[]? wav = null;
        try
        {
            var made = Stopwatch.StartNew();
            wav = await Task.Run(() => SoundSynth.RenderWav(cues, _speed, _seed));
            if (made.ElapsedMilliseconds > 150) Log.Info($"Making the paid animation's sound took {made.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            Log.Error("Making the paid animation's sound failed", ex);
        }
        if (_stopped) return; // replaced by a newer one meanwhile
        if (wav is not null) CelebrationSound.Play(wav);
        Run();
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
            _celebration.Advance(Math.Clamp(dt, 0, 0.05) * _speed);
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
            Stop(cutSound: true);
        }
    }

    /// <summary>Ends the animation and closes the window. The sound rings out unless <paramref name="cutSound"/>.</summary>
    public void Stop(bool cutSound = false)
    {
        if (cutSound && _sound) CelebrationSound.Stop();
        if (_stopped) return;
        Halt();
        Close();
    }

    private void Halt()
    {
        if (_stopped) return;
        _stopped = true;
        CompositionTarget.Rendering -= OnRendering;
        _failsafe?.Stop();
        double seconds = _clock.Elapsed.TotalSeconds;
        if (seconds > 0.5)
        {
            Log.Info($"Paid animation {_kind} ({_speedSetting}, {_stage.Description}{(_sound ? ", with sound" : "")}): " +
                     $"{_frames} frames in {seconds:0.0} s ({_frames / seconds:0} fps)");
        }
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
    public const long WS_EX_TOPMOST = 0x8;
    public const long WS_EX_TRANSPARENT = 0x20;
    public const long WS_EX_TOOLWINDOW = 0x80;
    public const long WS_EX_LAYERED = 0x80000;
    public const long WS_EX_NOACTIVATE = 0x08000000;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint GW_HWNDPREV = 3;
    public static readonly nint HWND_TOP = 0;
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

    [DllImport("user32.dll")]
    public static extern nint GetWindow(nint hwnd, uint command);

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

using System.Windows.Threading;
using BillReminder.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace BillReminder.App.Services;

/// <summary>
/// The notification-area icon. It pulses (amber when bills are due, red when any is overdue) until the
/// user dismisses the glow from its right-click menu; with flashing turned off in Settings it stays still in that
/// color instead. Windows re-adds it automatically if Explorer restarts.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _dismissItem;
    private readonly WinForms.ToolStripMenuItem _widgetItem;
    private readonly Drawing.Icon _normal;
    private readonly Drawing.Icon[] _dueFrames;
    private readonly Drawing.Icon[] _overdueFrames;
    private readonly DispatcherTimer _animation;
    private GlowLevel _level = GlowLevel.None;
    private bool _flash = true;
    private int _frame;
    private int _glowingCount;
    private bool _disposed;

    public TrayIcon()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;

        int size = Math.Max(16, WinForms.SystemInformation.SmallIconSize.Width);
        _normal = IconFactory.CreateNormal(size);
        _dueFrames = IconFactory.CreateGlowFrames(size, GlowLevel.Due);
        _overdueFrames = IconFactory.CreateGlowFrames(size, GlowLevel.Overdue);

        var font = new Drawing.Font("Segoe UI", 11f);
        _menu = new WinForms.ContextMenuStrip { Font = font, ShowImageMargin = false, Padding = new WinForms.Padding(2, 4, 2, 4) };

        var open = new WinForms.ToolStripMenuItem("Open Ready Bill Reminder") { Font = new Drawing.Font(font, Drawing.FontStyle.Bold) };
        open.Click += (_, _) => Raise(OpenRequested);

        _dismissItem = new WinForms.ToolStripMenuItem("Dismiss glow");
        _dismissItem.Click += (_, _) => Raise(DismissGlowRequested);

        var add = new WinForms.ToolStripMenuItem("Add a bill…");
        add.Click += (_, _) => Raise(AddBillRequested);

        var settings = new WinForms.ToolStripMenuItem("Settings…");
        settings.Click += (_, _) => Raise(SettingsRequested);

        _widgetItem = new WinForms.ToolStripMenuItem("Desktop widget");
        _widgetItem.Click += (_, _) => Raise(WidgetToggleRequested);

        var exit = new WinForms.ToolStripMenuItem("Exit (reminders stop)");
        exit.Click += (_, _) => Raise(ExitRequested);

        _menu.Items.AddRange(
        [
            open,
            _dismissItem,
            new WinForms.ToolStripSeparator(),
            add,
            _widgetItem,
            settings,
            new WinForms.ToolStripSeparator(),
            exit,
        ]);
        _menu.Opening += (_, _) =>
        {
            UpdateDismissItem();
            _widgetItem.Text = IsWidgetShown?.Invoke() == true ? "Hide desktop widget" : "Show desktop widget";
        };

        _icon = new WinForms.NotifyIcon
        {
            Icon = _normal,
            Text = "Ready Bill Reminder",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) Raise(OpenRequested);
        };
        _icon.BalloonTipClicked += (_, _) => Raise(_balloonClick ?? OpenRequested);

        _animation = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(75) };
        _animation.Tick += (_, _) => ShowNextFrame();
    }

    public event Action? OpenRequested;
    public event Action? DismissGlowRequested;
    public event Action? AddBillRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;
    public event Action? WidgetToggleRequested;

    /// <summary>Asked when the menu opens, to label the widget item "Show" or "Hide".</summary>
    public Func<bool>? IsWidgetShown { get; set; }

    public GlowLevel Level => _level;

    public void SetGlow(GlowLevel level, int glowingCount, bool flash)
    {
        if (_disposed) return;
        _glowingCount = glowingCount;
        if (level == _level && flash == _flash) return;

        _level = level;
        _flash = flash;
        _animation.Stop();
        if (level == GlowLevel.None)
        {
            _icon.Icon = _normal;
        }
        else if (flash)
        {
            _frame = 0;
            ShowNextFrame();
            _animation.Start();
        }
        else
        {
            _icon.Icon = Frames[IconFactory.SteadyGlowFrame];
        }
    }

    private Drawing.Icon[] Frames => _level == GlowLevel.Overdue ? _overdueFrames : _dueFrames;

    public void SetTooltip(string text)
    {
        if (_disposed) return;
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    /// <summary>What clicking the last message does (null: open the main window).</summary>
    private Action? _balloonClick;

    public void ShowBalloon(string title, string text, bool warning, Action? onClick = null)
    {
        if (_disposed) return;
        _balloonClick = onClick;
        _icon.ShowBalloonTip(
            15000,
            title.Length > 63 ? title[..62] + "…" : title,
            text.Length > 255 ? text[..254] + "…" : text,
            warning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
    }

    private void ShowNextFrame()
    {
        var frames = Frames;
        _icon.Icon = frames[_frame];
        _frame = (_frame + 1) % frames.Length;
    }

    private void UpdateDismissItem()
    {
        _dismissItem.Enabled = _glowingCount > 0;
        _dismissItem.Text = _glowingCount switch
        {
            0 => "Dismiss glow (nothing glowing)",
            1 => "Dismiss glow (1 bill)",
            _ => $"Dismiss glow ({_glowingCount} bills)",
        };
    }

    /// <summary>Runs the handler after the menu has closed.</summary>
    private void Raise(Action? handler)
    {
        if (handler is null) return;
        _dispatcher.BeginInvoke(handler, DispatcherPriority.Normal);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _animation.Stop();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _normal.Dispose();
        foreach (var icon in _dueFrames) icon.Dispose();
        foreach (var icon in _overdueFrames) icon.Dispose();
    }
}

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BillReminder.Core;

namespace BillReminder.App.Services;

/// <summary>The icon artwork choices. All are a rounded tile (whose color pulses when glowing) with a symbol on it.</summary>
internal enum IconDesign
{
    /// <summary>The original: a "$" on the tile.</summary>
    Dollar,
    /// <summary>A calendar page with a "$" on it.</summary>
    CalendarDollar,
    /// <summary>A reminder bell with a "$" coin.</summary>
    BellDollar,
    /// <summary>A bill/receipt with a "paid" check badge.</summary>
    ReceiptCheck,
    /// <summary>A calendar page with a check mark.</summary>
    CalendarCheck,
}

/// <summary>Every color an icon uses.</summary>
/// <param name="Edge">Tile color at the edges.</param>
/// <param name="Center">Tile color toward the middle.</param>
/// <param name="Shape">The main symbol (calendar page, bell, receipt).</param>
/// <param name="Detail">Marks drawn on the symbol ("$", check, lines).</param>
/// <param name="Ring">Calendar binder rings.</param>
/// <param name="BadgeFill">Coin / check badge background.</param>
/// <param name="BadgeMark">The "$" or check on the badge.</param>
/// <param name="BadgeOutline">Optional ring around the badge (Color.Empty for none).</param>
/// <param name="TileOutline">Optional rim around the tile, so a dark tile still shows on a dark taskbar.</param>
internal readonly record struct IconColors(
    Color Edge, Color Center, Color Shape, Color Detail, Color Ring,
    Color BadgeFill, Color BadgeMark, Color BadgeOutline, Color TileOutline = default);

/// <summary>
/// Draws the app icon. The same code makes the program icon (app.ico, via tools/IconTool) and the tray icon,
/// including the pulsing amber (due) / red (overdue) glow frames, so they always match.
/// </summary>
internal static class IconFactory
{
    public const int GlowFrameCount = 24;

    /// <summary>The design and colors used by the app.</summary>
    public const IconDesign CurrentDesign = IconDesign.CalendarDollar;
    public static IconColors CurrentColors => BlackGold;

    private static readonly Color White = Color.White;

    /// <summary>Blue tile, white symbol.</summary>
    public static readonly IconColors Blue = new(
        Edge: Color.FromArgb(0x1D, 0x4E, 0xD8), Center: Color.FromArgb(0x60, 0xA5, 0xFA),
        Shape: White, Detail: Color.FromArgb(0x1D, 0x4E, 0xD8), Ring: Color.FromArgb(0x13, 0x33, 0x8C),
        BadgeFill: Color.FromArgb(0xFB, 0xBF, 0x24), BadgeMark: Color.FromArgb(0x78, 0x35, 0x0F), BadgeOutline: Color.Empty);

    /// <summary>Black tile, gold symbol (matches the Black &amp; gold theme).</summary>
    public static readonly IconColors BlackGold = new(
        Edge: Color.FromArgb(0x08, 0x08, 0x08), Center: Color.FromArgb(0x2E, 0x2A, 0x20),
        Shape: Color.FromArgb(0xF7, 0xC5, 0x1E), Detail: Color.FromArgb(0x0B, 0x0B, 0x0B), Ring: Color.FromArgb(0xB8, 0x92, 0x0A),
        BadgeFill: Color.FromArgb(0x10, 0x10, 0x10), BadgeMark: Color.FromArgb(0xF7, 0xC5, 0x1E), BadgeOutline: Color.FromArgb(0xF7, 0xC5, 0x1E),
        TileOutline: Color.FromArgb(0xB8, 0x92, 0x0A));

    public static Icon CreateNormal(int size)
    {
        using var bitmap = Render(size, CurrentDesign, CurrentColors);
        return ToIcon(bitmap);
    }

    public static Icon[] CreateGlowFrames(int size, GlowLevel level)
    {
        var frames = new Icon[GlowFrameCount];
        for (int i = 0; i < GlowFrameCount; i++)
        {
            double t = (1 - Math.Cos(2 * Math.PI * i / GlowFrameCount)) / 2; // dim -> bright -> dim
            using var bitmap = Render(size, CurrentDesign, GlowColors(level, t));
            frames[i] = ToIcon(bitmap);
        }
        return frames;
    }

    /// <summary>
    /// Colors for a glow frame (<paramref name="t"/> runs 0 = dim to 1 = brightest): the tile pulses amber or red
    /// with a white symbol, whatever the normal color scheme, so an alert always stands out.
    /// </summary>
    public static IconColors GlowColors(GlowLevel level, double t)
    {
        var (edge, center) = level == GlowLevel.Overdue
            ? (Lerp(Color.FromArgb(0x99, 0x1B, 0x1B), Color.FromArgb(0xEF, 0x44, 0x44), t),
               Lerp(Color.FromArgb(0xDC, 0x26, 0x26), Color.FromArgb(0xFE, 0xCA, 0xCA), t))
            : (Lerp(Color.FromArgb(0xC2, 0x41, 0x0C), Color.FromArgb(0xF5, 0x9E, 0x0B), t),
               Lerp(Color.FromArgb(0xF9, 0x73, 0x16), Color.FromArgb(0xFD, 0xE6, 0x8A), t));
        return Blue with { Edge = edge, Center = center, Detail = edge, Ring = Lerp(edge, Color.Black, 0.35) };
    }

    public static Bitmap Render(int size, IconDesign design, IconColors colors)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float s = size;
        DrawTile(g, s, colors);
        switch (design)
        {
            case IconDesign.CalendarDollar:
                DrawCalendar(g, s, colors);
                FillGlyph(g, "$", s * 0.5f, s * 0.615f, s * 0.30f, colors.Detail);
                break;
            case IconDesign.CalendarCheck:
                DrawCalendar(g, s, colors);
                DrawCheck(g, s, colors.Detail, [(0.355f, 0.605f), (0.455f, 0.705f), (0.655f, 0.495f)], 0.08f);
                break;
            case IconDesign.BellDollar:
                DrawBell(g, s, colors);
                break;
            case IconDesign.ReceiptCheck:
                DrawReceipt(g, s, colors);
                break;
            default:
                FillGlyph(g, "$", s * 0.5f, s * 0.5f, s * 0.70f, colors.Shape);
                break;
        }
        return bitmap;
    }

    // ----- Pieces -----

    private static void DrawTile(Graphics g, float s, IconColors c)
    {
        float inset = Math.Max(0.5f, s * 0.03f);
        using var body = RoundedRect(new RectangleF(inset, inset, s - 2 * inset, s - 2 * inset), s * 0.22f);
        using var fill = new PathGradientBrush(body)
        {
            CenterColor = c.Center,
            SurroundColors = [c.Edge],
            CenterPoint = new PointF(s / 2f, s * 0.42f),
        };
        g.FillPath(fill, body);

        if (c.TileOutline != default && !c.TileOutline.IsEmpty)
        {
            float width = Math.Max(1f, s * 0.025f);
            float inner = inset + width / 2;
            using var rim = RoundedRect(new RectangleF(inner, inner, s - 2 * inner, s - 2 * inner), s * 0.20f);
            using var pen = new Pen(c.TileOutline, width);
            g.DrawPath(pen, rim);
        }
    }

    private static void DrawCalendar(Graphics g, float s, IconColors c)
    {
        using var page = RoundedRect(Rect(s, 0.20f, 0.25f, 0.80f, 0.82f), s * 0.08f);
        using (var shape = new SolidBrush(c.Shape)) g.FillPath(shape, page);

        // Header band across the top of the page.
        var oldClip = g.Clip;
        g.SetClip(page);
        using (var band = new SolidBrush(Lerp(c.Detail, c.Shape, 0.55)))
            g.FillRectangle(band, Rect(s, 0.20f, 0.25f, 0.80f, 0.405f));
        g.Clip = oldClip;

        // Two binder rings poking above the page.
        using var ringBrush = new SolidBrush(c.Ring);
        foreach (var x in new[] { 0.335f, 0.605f })
        {
            using var ring = RoundedRect(Rect(s, x, 0.18f, x + 0.06f, 0.32f), s * 0.03f);
            g.FillPath(ringBrush, ring);
        }
    }

    private static void DrawBell(Graphics g, float s, IconColors c)
    {
        using var shape = new SolidBrush(c.Shape);
        using var bell = new GraphicsPath();
        bell.StartFigure();
        bell.AddBezier(P(s, 0.50f, 0.22f), P(s, 0.35f, 0.22f), P(s, 0.31f, 0.34f), P(s, 0.31f, 0.47f));
        bell.AddLine(P(s, 0.31f, 0.47f), P(s, 0.31f, 0.58f));
        bell.AddBezier(P(s, 0.31f, 0.58f), P(s, 0.31f, 0.64f), P(s, 0.24f, 0.67f), P(s, 0.22f, 0.71f));
        bell.AddLine(P(s, 0.22f, 0.71f), P(s, 0.78f, 0.71f));
        bell.AddBezier(P(s, 0.78f, 0.71f), P(s, 0.76f, 0.67f), P(s, 0.69f, 0.64f), P(s, 0.69f, 0.58f));
        bell.AddLine(P(s, 0.69f, 0.58f), P(s, 0.69f, 0.47f));
        bell.AddBezier(P(s, 0.69f, 0.47f), P(s, 0.69f, 0.34f), P(s, 0.65f, 0.22f), P(s, 0.50f, 0.22f));
        bell.CloseFigure();
        g.FillPath(shape, bell);
        g.FillEllipse(shape, Circle(s, 0.50f, 0.19f, 0.05f));  // knob
        g.FillEllipse(shape, Circle(s, 0.50f, 0.765f, 0.07f)); // clapper

        DrawBadge(g, s, c, 0.72f, 0.70f, 0.18f);
        FillGlyph(g, "$", s * 0.72f, s * 0.70f, s * 0.24f, c.BadgeMark);
    }

    private static void DrawReceipt(Graphics g, float s, IconColors c)
    {
        using var shape = new SolidBrush(c.Shape);
        using var paper = new GraphicsPath();
        var points = new List<PointF> { P(s, 0.25f, 0.18f), P(s, 0.69f, 0.18f) };
        // Zig-zag torn bottom edge, right to left.
        float left = 0.25f, right = 0.69f;
        int teeth = 4;
        float step = (right - left) / (teeth * 2);
        for (int i = 0; i <= teeth * 2; i++)
            points.Add(P(s, right - i * step, i % 2 == 0 ? 0.82f : 0.76f));
        paper.AddPolygon(points.ToArray());
        g.FillPath(shape, paper);

        // Printed lines.
        using var ink = new SolidBrush(Lerp(c.Detail, c.Shape, 0.30));
        foreach (var (y, x1) in new[] { (0.29f, 0.61f), (0.39f, 0.61f), (0.49f, 0.50f) })
        {
            using var line = RoundedRect(Rect(s, 0.33f, y, x1, y + 0.05f), s * 0.02f);
            g.FillPath(ink, line);
        }

        // "Paid" check badge (green on the blue icon).
        var badge = c.BadgeOutline.IsEmpty ? c with { BadgeFill = Color.FromArgb(0x16, 0xA3, 0x4A), BadgeMark = White } : c;
        DrawBadge(g, s, badge, 0.70f, 0.70f, 0.19f);
        DrawCheck(g, s, badge.BadgeMark, [(0.615f, 0.70f), (0.68f, 0.765f), (0.785f, 0.645f)], 0.06f);
    }

    /// <summary>A round badge, separated from the symbol behind it by a ring of tile color.</summary>
    private static void DrawBadge(Graphics g, float s, IconColors c, float cx, float cy, float r)
    {
        using (var gap = new SolidBrush(c.Edge)) g.FillEllipse(gap, Circle(s, cx, cy, r + 0.035f));
        if (!c.BadgeOutline.IsEmpty)
        {
            using var outline = new SolidBrush(c.BadgeOutline);
            g.FillEllipse(outline, Circle(s, cx, cy, r));
            r -= 0.03f;
        }
        using var fill = new SolidBrush(c.BadgeFill);
        g.FillEllipse(fill, Circle(s, cx, cy, r));
    }

    private static void DrawCheck(Graphics g, float s, Color color, (float X, float Y)[] points, float width)
    {
        using var pen = new Pen(color, Math.Max(1.2f, s * width))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        g.DrawLines(pen, points.Select(p => P(s, p.X, p.Y)).ToArray());
    }

    /// <summary>Draws text (like "$") scaled and centered by its actual outline.</summary>
    private static void FillGlyph(Graphics g, string text, float cx, float cy, float height, Color color)
    {
        using var path = new GraphicsPath();
        using var family = new FontFamily("Segoe UI");
        path.AddString(text, family, (int)FontStyle.Bold, 100f, new PointF(0, 0), StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        float scale = height / bounds.Height;
        using var matrix = new Matrix();
        matrix.Translate(cx, cy);
        matrix.Scale(scale, scale);
        matrix.Translate(-(bounds.X + bounds.Width / 2), -(bounds.Y + bounds.Height / 2));
        path.Transform(matrix);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    // ----- Geometry helpers (coordinates are fractions of the icon size) -----

    private static PointF P(float s, float x, float y) => new(x * s, y * s);

    private static RectangleF Rect(float s, float x0, float y0, float x1, float y1) => new(x0 * s, y0 * s, (x1 - x0) * s, (y1 - y0) * s);

    private static RectangleF Circle(float s, float cx, float cy, float r) => new((cx - r) * s, (cy - r) * s, 2 * r * s, 2 * r * s);

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t),
        (int)Math.Round(a.G + (b.G - a.G) * t),
        (int)Math.Round(a.B + (b.B - a.B) * t));

    private static Icon ToIcon(Bitmap bitmap)
    {
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone(); // Clone owns its own copy of the handle.
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}

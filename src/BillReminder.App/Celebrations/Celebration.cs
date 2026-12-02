using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BillReminder.Core;

namespace BillReminder.App.Celebrations;

/// <summary>
/// One run of a paid animation. It works in device-independent pixels inside an area the size of the overlay, and
/// is moved forward and drawn once per frame. It knows nothing about windows or timers, so it can also be rendered
/// straight to images (see tools/AnimationPreview).
/// </summary>
internal abstract class Celebration
{
    protected Celebration(Size area, Point focus, int seed)
    {
        Area = area;
        Focus = focus;
        Random = new Random(seed);
        Scale = Math.Clamp(Math.Min(area.Width, area.Height) / 900.0, 0.7, 1.8);
    }

    /// <summary>The size of the overlay.</summary>
    public Size Area { get; }

    /// <summary>Where the bill was marked paid (the centre of that window), for the animations that play in one spot.</summary>
    public Point Focus { get; }

    /// <summary>Size multiplier, so pieces look right on small and large screens.</summary>
    protected double Scale { get; }

    protected Random Random { get; }

    public double Elapsed { get; private set; }

    public abstract double Duration { get; }

    public bool IsFinished => Elapsed >= Duration;

    public void Advance(double seconds)
    {
        if (seconds <= 0) return;
        Elapsed += seconds;
        Update(seconds);
    }

    protected abstract void Update(double dt);

    public abstract void Draw(DrawingContext dc);

    /// <summary>
    /// The sound that goes with this run, as moments on the animation's own clock (so a burst sounds when it's seen).
    /// It's worked out from the same numbers the animation uses, before the animation starts.
    /// </summary>
    public abstract IEnumerable<SoundCue> SoundCues();

    /// <summary>1 until the last <paramref name="seconds"/> of the animation, then down to 0.</summary>
    protected double EndFade(double seconds) => Math.Clamp((Duration - Elapsed) / seconds, 0, 1);

    protected double Range(double min, double max) => min + Random.NextDouble() * (max - min);

    protected T Pick<T>(IReadOnlyList<T> items) => items[Random.Next(items.Count)];

    public static Celebration Create(PaidAnimation kind, Size area, Point focus, string? caption, int seed) => kind switch
    {
        PaidAnimation.Fireworks => new FireworksCelebration(area, focus, seed),
        PaidAnimation.CoinShower => new CoinShowerCelebration(area, focus, seed),
        PaidAnimation.PaidStamp => new PaidStampCelebration(area, focus, caption, seed),
        PaidAnimation.Balloons => new BalloonsCelebration(area, focus, seed),
        PaidAnimation.CheckMark => new CheckMarkCelebration(area, focus, seed),
        _ => new ConfettiCelebration(area, focus, seed),
    };

    /// <summary>Turns "Surprise me" into one of the real animations.</summary>
    public static PaidAnimation Resolve(PaidAnimation kind, Random random) =>
        kind == PaidAnimation.Surprise || !Enum.IsDefined(kind) ? (PaidAnimation)random.Next((int)PaidAnimation.Surprise) : kind;

    /// <summary>The choices shown in Settings, in order.</summary>
    public static readonly IReadOnlyList<(PaidAnimation Kind, string Name)> Choices =
    [
        (PaidAnimation.Confetti, "Confetti"),
        (PaidAnimation.Fireworks, "Fireworks"),
        (PaidAnimation.CoinShower, "Coin shower"),
        (PaidAnimation.PaidStamp, "“Paid” stamp"),
        (PaidAnimation.Balloons, "Balloons"),
        (PaidAnimation.CheckMark, "Check mark"),
        (PaidAnimation.Surprise, "Surprise me (a different one each time)"),
    ];
}

/// <summary>Bright party colours shared by the animations.</summary>
internal static class Festive
{
    public static readonly Color[] Colors =
    [
        Color.FromRgb(0xFF, 0x4D, 0x6D), // raspberry
        Color.FromRgb(0xFF, 0xB7, 0x03), // amber
        Color.FromRgb(0x2E, 0xC4, 0xB6), // teal
        Color.FromRgb(0x3A, 0x86, 0xFF), // blue
        Color.FromRgb(0x83, 0x38, 0xEC), // violet
        Color.FromRgb(0x06, 0xD6, 0xA0), // mint
        Color.FromRgb(0xFB, 0x56, 0x07), // orange
        Color.FromRgb(0xFF, 0xD6, 0x0A), // yellow
    ];

    public static Color Lighten(Color c, double amount) => Color.FromArgb(c.A,
        (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));

    public static Color Darken(Color c, double amount) => Color.FromArgb(c.A,
        (byte)(c.R * (1 - amount)), (byte)(c.G * (1 - amount)), (byte)(c.B * (1 - amount)));

    public static SolidColorBrush Brush(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public static Pen Pen(Brush brush, double thickness, bool round = true)
    {
        var pen = new Pen(brush, thickness);
        if (round)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }
        pen.Freeze();
        return pen;
    }

    /// <summary>Text as a shape, centred on (0, 0).</summary>
    public static Geometry Text(string text, string fonts, FontWeight weight, double size)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(fonts), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.Black, 1.0);
        var geometry = formatted.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.IsEmpty) return Geometry.Empty;
        geometry.Transform = new TranslateTransform(-(bounds.Left + bounds.Width / 2), -(bounds.Top + bounds.Height / 2));
        var flat = geometry.GetFlattenedPathGeometry(0.1, ToleranceType.Absolute);
        flat.Freeze();
        return flat;
    }
}

/// <summary>Frozen brushes of one colour at a range of opacities, so pieces that fade one by one don't create a brush every frame.</summary>
internal sealed class FadingBrush
{
    private const int Steps = 32;
    private readonly SolidColorBrush[] _brushes = new SolidColorBrush[Steps + 1];

    public FadingBrush(Color color)
    {
        Color = color;
        for (int i = 0; i <= Steps; i++)
            _brushes[i] = Festive.Brush(Color.FromArgb((byte)(color.A * i / Steps), color.R, color.G, color.B));
    }

    public Color Color { get; }

    public Brush At(double opacity) => _brushes[(int)Math.Round(Math.Clamp(opacity, 0, 1) * Steps)];
}

/// <summary>Like <see cref="FadingBrush"/>, for lines.</summary>
internal sealed class FadingPen
{
    private const int Steps = 32;
    private readonly Pen[] _pens = new Pen[Steps + 1];

    public FadingPen(Color color, double thickness)
    {
        var brushes = new FadingBrush(color);
        for (int i = 0; i <= Steps; i++) _pens[i] = Festive.Pen(brushes.At((double)i / Steps), thickness);
    }

    public Pen At(double opacity) => _pens[(int)Math.Round(Math.Clamp(opacity, 0, 1) * Steps)];
}

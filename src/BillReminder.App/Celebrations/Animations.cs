using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BillReminder.Core;

namespace BillReminder.App.Celebrations;

/// <summary>Two confetti cannons fire from the bottom corners; the paper flutters down, flipping as it falls.</summary>
internal sealed class ConfettiCelebration : Celebration
{
    private sealed class Piece
    {
        public double X, Y, VX, VY, Angle, Spin, Flip, FlipSpeed, Sway, SwaySpeed, SwayAmount, Width, Height, Delay;
        public int Shape; // 0 rectangle, 1 circle, 2 ribbon
        public Brush Front = null!, Back = null!;
    }

    private const double Drag = 2.0;
    private readonly List<Piece> _pieces = [];
    private readonly double _gravity;

    public ConfettiCelebration(Size area, Point focus, int seed) : base(area, focus, seed)
    {
        double w = area.Width, h = area.Height;
        _gravity = 0.7 * h;
        var colors = Festive.Colors.Select(c => (Front: Festive.Brush(c), Back: Festive.Brush(Festive.Darken(c, 0.25)))).ToArray();
        int perCannon = (int)Math.Clamp(w / 9, Math.Min(110, w / 4), 190); // fewer pieces in a small window

        foreach (int side in new[] { -1, 1 })
        {
            double x0 = side < 0 ? 0.04 * w : 0.96 * w;
            for (int i = 0; i < perCannon; i++)
            {
                double tilt = Range(10, 36) * Math.PI / 180; // lean in towards the middle
                double speed = Range(1.5, 2.8) * h;
                var (front, back) = Pick(colors);
                int shape = Random.NextDouble() switch { < 0.6 => 0, < 0.8 => 1, _ => 2 };
                _pieces.Add(new Piece
                {
                    X = x0 + Range(-10, 10),
                    Y = h + 12,
                    VX = -side * Math.Sin(tilt) * speed,
                    VY = -Math.Cos(tilt) * speed,
                    Angle = Range(0, 360),
                    Spin = Range(-420, 420),
                    Flip = Range(0, Math.PI * 2),
                    FlipSpeed = Range(5, 13),
                    Sway = Range(0, Math.PI * 2),
                    SwaySpeed = Range(2.5, 5),
                    SwayAmount = Range(10, 28) * Scale,
                    Width = shape == 2 ? 5.5 * Scale : Range(10, 15) * Scale,
                    Height = shape == 2 ? Range(22, 30) * Scale : Range(14, 21) * Scale,
                    Delay = Range(0, 0.22),
                    Shape = shape,
                    Front = front,
                    Back = back,
                });
            }
        }
    }

    public override double Duration => 4.4;

    public override IEnumerable<SoundCue> SoundCues() =>
    [
        new(0.0, SoundEffect.Pop),
        new(0.06, SoundEffect.Pop, Volume: 0.9, Pitch: 0.88),
        new(0.1, SoundEffect.PartyHorn, Volume: 0.9),
        new(0.35, SoundEffect.Rustle, Length: 3.4),
    ];

    protected override void Update(double dt)
    {
        double damping = Math.Exp(-Drag * dt);
        foreach (var p in _pieces)
        {
            if (Elapsed < p.Delay) continue;
            p.VX *= damping;
            p.VY = p.VY * damping + _gravity * dt;
            p.X += p.VX * dt;
            p.Y += p.VY * dt;
            p.Angle += p.Spin * dt;
            p.Flip += p.FlipSpeed * dt;
            p.Sway += p.SwaySpeed * dt;
        }
    }

    public override void Draw(DrawingContext dc)
    {
        dc.PushOpacity(EndFade(0.8));
        foreach (var p in _pieces)
        {
            if (Elapsed < p.Delay || p.Y > Area.Height + 40) continue;

            // Paper sways more once it has slowed down and is drifting.
            double drift = Math.Clamp(1 - Math.Abs(p.VY) / (1.2 * Area.Height), 0, 1);
            double x = p.X + Math.Sin(p.Sway) * p.SwayAmount * drift;
            double flip = Math.Cos(p.Flip);
            var m = Matrix.Identity;
            m.Scale(1, Math.Max(Math.Abs(flip), 0.12));
            m.Rotate(p.Angle);
            m.Translate(x, p.Y);
            dc.PushTransform(new MatrixTransform(m));
            var brush = flip >= 0 ? p.Front : p.Back;
            if (p.Shape == 1) dc.DrawEllipse(brush, null, new Point(0, 0), p.Width * 0.45, p.Width * 0.45);
            else dc.DrawRectangle(brush, null, new Rect(-p.Width / 2, -p.Height / 2, p.Width, p.Height));
            dc.Pop();
        }
        dc.Pop();
    }
}

/// <summary>Rockets rise from the bottom and burst into peonies, rings and golden willows around where the bill was paid.</summary>
internal sealed class FireworksCelebration : Celebration
{
    private enum Style { Peony, Ring, Willow }

    private sealed class Shell
    {
        public double LaunchAt, RiseTime, X0, X1, Y1;
        public Style Style;
        public Color Color, Accent;
        public bool Burst;
    }

    private sealed class Spark
    {
        public double X, Y, VX, VY, Age, Life, Twinkle, Gravity, Drag;
        public FadingBrush Brush = null!;
        public FadingPen Trail = null!;
    }

    private sealed class Flash
    {
        public double X, Y, Age;
        public Color Color;
    }

    private static readonly Color[] ShellColors =
    [
        Color.FromRgb(0xFF, 0x5A, 0x7A), Color.FromRgb(0x4F, 0xC3, 0xFF), Color.FromRgb(0xFF, 0xD1, 0x4A),
        Color.FromRgb(0x7C, 0xF2, 0x9C), Color.FromRgb(0xC0, 0x84, 0xFC), Color.FromRgb(0xFF, 0x9F, 0x43),
    ];

    private static readonly Color Gold = Color.FromRgb(0xFF, 0xC8, 0x57);

    private readonly List<Shell> _shells = [];
    private readonly List<Spark> _sparks = [];
    private readonly List<Flash> _flashes = [];
    private readonly Dictionary<Color, (FadingBrush Brush, FadingPen Trail)> _paints = [];
    private readonly FadingBrush _rocket = new(Color.FromRgb(0xFF, 0xF4, 0xD6));

    public FireworksCelebration(Size area, Point focus, int seed) : base(area, focus, seed)
    {
        double w = area.Width, h = area.Height;
        int count = 7;
        for (int i = 0; i < count; i++)
        {
            double x1 = Math.Clamp(focus.X + Range(-0.36, 0.36) * w, 0.1 * w, 0.9 * w);
            var style = Random.NextDouble() switch { < 0.5 => Style.Peony, < 0.8 => Style.Ring, _ => Style.Willow };
            var color = style == Style.Willow ? Gold : Pick(ShellColors);
            _shells.Add(new Shell
            {
                LaunchAt = i * 0.42 + Range(0, 0.12),
                RiseTime = Range(0.7, 0.95),
                X0 = x1 + Range(-0.05, 0.05) * w,
                X1 = x1,
                Y1 = Range(0.14, 0.42) * h,
                Style = style,
                Color = color,
                Accent = Random.NextDouble() < 0.4 ? Pick(ShellColors) : Festive.Lighten(color, 0.55),
            });
        }
    }

    public override double Duration => 5.0;

    public override IEnumerable<SoundCue> SoundCues()
    {
        for (int i = 0; i < _shells.Count; i++)
        {
            var shell = _shells[i];
            double burst = shell.LaunchAt + shell.RiseTime;
            double pitch = 0.88 + 0.06 * (i % 5);
            yield return new SoundCue(shell.LaunchAt, SoundEffect.Whistle, Volume: 0.8, Pitch: pitch, Length: shell.RiseTime);
            yield return new SoundCue(burst, SoundEffect.Boom, Volume: 0.75 + 0.05 * (i % 4), Pitch: 2 - pitch);
            yield return new SoundCue(burst + 0.2, SoundEffect.Crackle, Volume: 0.8, Length: shell.Style == Style.Willow ? 1.4 : 0.9);
        }
    }

    private (FadingBrush Brush, FadingPen Trail) Paint(Color c)
    {
        if (!_paints.TryGetValue(c, out var paint))
        {
            paint = (new FadingBrush(c), new FadingPen(c, 2.6 * Scale));
            _paints[c] = paint;
        }
        return paint;
    }

    protected override void Update(double dt)
    {
        foreach (var shell in _shells)
        {
            if (shell.Burst || Elapsed < shell.LaunchAt + shell.RiseTime) continue;
            shell.Burst = true;
            Explode(shell);
        }

        foreach (var s in _sparks)
        {
            double damping = Math.Exp(-s.Drag * dt);
            s.VX *= damping;
            s.VY = s.VY * damping + s.Gravity * dt;
            s.X += s.VX * dt;
            s.Y += s.VY * dt;
            s.Age += dt;
        }
        _sparks.RemoveAll(s => s.Age >= s.Life);

        foreach (var f in _flashes) f.Age += dt;
        _flashes.RemoveAll(f => f.Age > 0.25);
    }

    private void Explode(Shell shell)
    {
        double h = Area.Height;
        double radius = Range(0.2, 0.27) * Math.Min(Area.Width, h) * (shell.Style == Style.Willow ? 1.1 : 1);
        int count = shell.Style == Style.Ring ? 64 : 96;
        double drag = shell.Style == Style.Willow ? 1.5 : 2.3;
        double gravity = (shell.Style == Style.Willow ? 0.2 : 0.11) * h;

        for (int i = 0; i < count; i++)
        {
            double angle = (i + Range(-0.3, 0.3)) / count * Math.PI * 2;
            double reach = shell.Style == Style.Ring ? Range(0.95, 1.02) : Math.Sqrt(Range(0.15, 1));
            double speed = radius * drag * reach;
            var color = Random.NextDouble() < 0.7 ? shell.Color : shell.Accent;
            var (brush, trail) = Paint(color);
            _sparks.Add(new Spark
            {
                X = shell.X1,
                Y = shell.Y1,
                VX = Math.Cos(angle) * speed,
                VY = Math.Sin(angle) * speed,
                Life = shell.Style == Style.Willow ? Range(1.8, 2.3) : Range(1.1, 1.6),
                Twinkle = Random.NextDouble() < 0.5 ? Range(0, Math.PI * 2) : -1,
                Gravity = gravity,
                Drag = drag,
                Brush = brush,
                Trail = trail,
            });
        }
        _flashes.Add(new Flash { X = shell.X1, Y = shell.Y1, Color = Festive.Lighten(shell.Color, 0.6) });
    }

    public override void Draw(DrawingContext dc)
    {
        dc.PushOpacity(EndFade(0.5));

        // Rising rockets with a short fading tail.
        foreach (var shell in _shells)
        {
            if (shell.Burst || Elapsed < shell.LaunchAt) continue;
            for (int j = 6; j >= 0; j--)
            {
                double p = (Elapsed - shell.LaunchAt) / shell.RiseTime - j * 0.03;
                if (p < 0) continue;
                var at = RocketAt(shell, p);
                double r = (2.6 - j * 0.3) * Scale;
                dc.DrawEllipse(_rocket.At(1 - j / 7.0), null, at, r, r);
            }
        }

        foreach (var f in _flashes)
        {
            double t = f.Age / 0.25;
            var brush = new RadialGradientBrush(Color.FromArgb((byte)(200 * (1 - t)), f.Color.R, f.Color.G, f.Color.B), Colors.Transparent);
            double r = (40 + 50 * t) * Scale;
            dc.DrawEllipse(brush, null, new Point(f.X, f.Y), r, r);
        }

        foreach (var s in _sparks)
        {
            double life = s.Age / s.Life;
            double alpha = Math.Pow(1 - life, 1.2);
            if (s.Twinkle >= 0 && life > 0.45) alpha *= 0.35 + 0.65 * Math.Abs(Math.Sin(s.Age * 38 + s.Twinkle));
            var head = new Point(s.X, s.Y);
            var tail = new Point(s.X - s.VX * 0.06, s.Y - s.VY * 0.06);
            dc.DrawLine(s.Trail.At(alpha * 0.8), tail, head);
            double r = 3.0 * Scale;
            dc.DrawEllipse(s.Brush.At(alpha), null, head, r, r);
        }

        dc.Pop();
    }

    private Point RocketAt(Shell shell, double p)
    {
        p = Math.Clamp(p, 0, 1);
        double eased = 1 - (1 - p) * (1 - p); // slows as it climbs
        return new Point(shell.X0 + (shell.X1 - shell.X0) * eased, Area.Height + (shell.Y1 - Area.Height) * eased);
    }
}

/// <summary>Gold coins rain down, spinning, and bounce to a stop at the bottom.</summary>
internal sealed class CoinShowerCelebration : Celebration
{
    private sealed class Coin
    {
        public double X, Y, VX, VY, Size, Spin, SpinSpeed, Delay, Glint = -1;
        public double StartY, StartVY;
        public int Bounces;
        public bool Resting;
    }

    private const double Bounce = 0.36;

    private static readonly Lazy<Drawing> Face = new(BuildFace);
    private readonly List<Coin> _coins = [];
    private readonly double _gravity;
    private readonly Brush _glint = Festive.Brush(Color.FromArgb(230, 255, 255, 255));

    public CoinShowerCelebration(Size area, Point focus, int seed) : base(area, focus, seed)
    {
        double w = area.Width, h = area.Height;
        _gravity = 1.6 * h;
        int count = (int)Math.Clamp(w / 55, Math.Min(26, w / 20), 50); // fewer coins in a small window
        for (int i = 0; i < count; i++)
        {
            double size = Range(30, 46) * Scale;
            var coin = new Coin
            {
                X = (i + Range(0.1, 0.9)) / count * w,
                Y = -size - Range(0, 0.2) * h,
                VX = Range(-0.04, 0.04) * w,
                VY = Range(0.05, 0.3) * h,
                Size = size,
                Spin = Range(0, Math.PI),
                SpinSpeed = Range(5, 11) * (Random.Next(2) == 0 ? -1 : 1),
                Delay = Range(0, 1.0),
            };
            coin.StartY = coin.Y;
            coin.StartVY = coin.VY;
            _coins.Add(coin);
        }
    }

    public override double Duration => 4.0;

    public override IEnumerable<SoundCue> SoundCues()
    {
        var cues = new List<SoundCue> { new(0, SoundEffect.Register) };
        double g = _gravity, h = Area.Height;
        foreach (var c in _coins)
        {
            // When each coin hits the floor, and its first bounce: the same falling as Update, worked out ahead.
            double floor = h - c.Size / 2 - 4;
            double drop = Math.Max(0, floor - c.StartY);
            double fall = (-c.StartVY + Math.Sqrt(c.StartVY * c.StartVY + 2 * g * drop)) / g;
            double at = c.Delay + fall;
            double pitch = 38 * Scale / c.Size; // bigger coins ring lower
            cues.Add(new SoundCue(at, SoundEffect.Clink, Volume: 0.8, Pitch: pitch));

            double up = (c.StartVY + g * fall) * Bounce;
            if (up >= 0.05 * h) cues.Add(new SoundCue(at + 2 * up / g, SoundEffect.Clink, Volume: 0.4, Pitch: pitch));
        }
        return cues.Where(c => c.At < Duration).OrderBy(c => c.At).Take(70);
    }

    protected override void Update(double dt)
    {
        foreach (var c in _coins)
        {
            if (Elapsed < c.Delay) continue;
            if (c.Glint >= 0) c.Glint += dt;

            if (c.Resting)
            {
                // Settle face up.
                double target = Math.Round(c.Spin / Math.PI) * Math.PI;
                c.Spin += (target - c.Spin) * Math.Min(1, 8 * dt);
                continue;
            }

            c.VY += _gravity * dt;
            c.X += c.VX * dt;
            c.Y += c.VY * dt;
            c.Spin += c.SpinSpeed * dt;

            double floor = Area.Height - c.Size / 2 - 4;
            if (c.Y >= floor && c.VY > 0)
            {
                c.Y = floor;
                c.Bounces++;
                if (c.Bounces == 1) c.Glint = 0;
                c.VY = -c.VY * Bounce;
                c.VX *= 0.6;
                c.SpinSpeed *= 0.5;
                if (c.Bounces >= 3 || Math.Abs(c.VY) < 0.05 * Area.Height) c.Resting = true;
            }
        }
    }

    public override void Draw(DrawingContext dc)
    {
        dc.PushOpacity(EndFade(0.7));
        foreach (var c in _coins)
        {
            if (Elapsed < c.Delay || c.Y < -c.Size) continue;
            double unit = c.Size / 100;
            double sx = Math.Max(Math.Abs(Math.Cos(c.Spin)), 0.1);
            var m = Matrix.Identity;
            m.Scale(unit * sx, unit);
            m.Translate(c.X, c.Y);
            dc.PushTransform(new MatrixTransform(m));
            dc.DrawDrawing(Face.Value);
            dc.Pop();

            if (c.Glint is >= 0 and < 0.3)
            {
                // A little sparkle where the coin first hits the ground.
                double g = Math.Sin(c.Glint / 0.3 * Math.PI) * 9 * Scale;
                var at = new Point(c.X + c.Size * 0.2, c.Y - c.Size * 0.3);
                dc.DrawEllipse(_glint, null, at, g, g * 0.18);
                dc.DrawEllipse(_glint, null, at, g * 0.18, g);
            }
        }
        dc.Pop();
    }

    /// <summary>A coin 100 units across, centred on (0, 0).</summary>
    private static Drawing BuildFace()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var body = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.35, 0.3),
                Center = new Point(0.42, 0.38),
                RadiusX = 0.75,
                RadiusY = 0.75,
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0xFF, 0xF0, 0xA0), 0),
                    new GradientStop(Color.FromRgb(0xF6, 0xC2, 0x2B), 0.45),
                    new GradientStop(Color.FromRgb(0xC8, 0x8A, 0x0A), 1),
                },
            };
            dc.DrawEllipse(body, Festive.Pen(Festive.Brush(Color.FromRgb(0x9A, 0x66, 0x00)), 5), new Point(0, 0), 48, 48);
            dc.DrawEllipse(null, Festive.Pen(Festive.Brush(Color.FromArgb(150, 0xFF, 0xF6, 0xC8)), 3), new Point(0, 0), 37, 37);
            dc.DrawEllipse(null, Festive.Pen(Festive.Brush(Color.FromArgb(110, 0x9A, 0x66, 0x00)), 2), new Point(1, 1.5), 37, 37);

            var dollar = Festive.Text("$", "Segoe UI, Arial", FontWeights.Bold, 62);
            dc.PushTransform(new TranslateTransform(1.2, 1.6));
            dc.DrawGeometry(Festive.Brush(Color.FromArgb(120, 0xFF, 0xF6, 0xC8)), null, dollar);
            dc.Pop();
            dc.DrawGeometry(Festive.Brush(Color.FromRgb(0xA8, 0x70, 0x00)), null, dollar);
        }
        group.Freeze();
        return group;
    }
}

/// <summary>A rubber "PAID" stamp slams down over the bill, with a little shake and a few ink spots.</summary>
internal sealed class PaidStampCelebration : Celebration
{
    private const double Impact = 0.2;
    private static readonly Color Ink = Color.FromRgb(0x1E, 0x8E, 0x3E);
    private readonly Drawing _stamp;
    private readonly Brush _texture;
    private readonly List<(Point At, double Radius)> _splats = [];
    private readonly Brush _ink = Festive.Brush(Ink);
    private readonly double _fit;

    public PaidStampCelebration(Size area, Point focus, string? caption, int seed) : base(area, focus, seed)
    {
        double s = Math.Clamp(Scale, 0.8, 1.4);
        var word = Festive.Text("PAID", "Segoe UI Black, Arial Black", FontWeights.Black, 118 * s);
        var text = Shorten(caption);
        var subtitle = text.Length == 0 ? Geometry.Empty : Festive.Text(text, "Segoe UI, Arial", FontWeights.Bold, 21 * s);

        double contentWidth = Math.Max(word.Bounds.Width, subtitle.IsEmpty() ? 0 : subtitle.Bounds.Width);
        double wordHeight = word.Bounds.Height;
        double gap = 12 * s;
        double subtitleHeight = subtitle.IsEmpty() ? 0 : subtitle.Bounds.Height + gap;
        double pad = 30 * s;
        var frame = new Rect(-contentWidth / 2 - pad, -(wordHeight + subtitleHeight) / 2 - pad * 0.8,
            contentWidth + pad * 2, wordHeight + subtitleHeight + pad * 1.6);
        double wordCenter = frame.Top + pad * 0.8 + wordHeight / 2;

        // Shrink the stamp to fit a small window (the widget), counting its tilt and the ink spots around it.
        double tilt = 11 * Math.PI / 180, margin = 2 * 34 * s;
        double tiltedWidth = frame.Width * Math.Cos(tilt) + frame.Height * Math.Sin(tilt) + margin;
        double tiltedHeight = frame.Width * Math.Sin(tilt) + frame.Height * Math.Cos(tilt) + margin;
        _fit = Math.Min(1, Math.Min(0.96 * area.Width / tiltedWidth, 0.92 * area.Height / tiltedHeight));

        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRoundedRectangle(null, Festive.Pen(_ink, 9 * s, round: false), frame, 16 * s, 16 * s);
            var inner = frame;
            inner.Inflate(-11 * s, -11 * s);
            dc.DrawRoundedRectangle(null, Festive.Pen(_ink, 3 * s, round: false), inner, 9 * s, 9 * s);
            dc.PushTransform(new TranslateTransform(0, wordCenter));
            dc.DrawGeometry(_ink, null, word);
            dc.Pop();
            if (!subtitle.IsEmpty())
            {
                dc.PushTransform(new TranslateTransform(0, wordCenter + wordHeight / 2 + gap + subtitle.Bounds.Height / 2));
                dc.DrawGeometry(_ink, null, subtitle);
                dc.Pop();
            }
        }
        group.Freeze();
        _stamp = group;
        _texture = BuildTexture();

        // Ink flicked out around the edge when it lands.
        for (int i = 0; i < 16; i++)
        {
            double angle = Range(0, Math.PI * 2);
            double ex = Math.Cos(angle), ey = Math.Sin(angle);
            double edge = Math.Min(frame.Width / 2 / Math.Max(Math.Abs(ex), 1e-3), frame.Height / 2 / Math.Max(Math.Abs(ey), 1e-3));
            double distance = edge + Range(6, 34) * s;
            _splats.Add((new Point(ex * distance, ey * distance), Range(1.5, 5) * s));
        }
    }

    public override double Duration => 2.6;

    public override IEnumerable<SoundCue> SoundCues() =>
    [
        new(0, SoundEffect.Whoosh, Volume: 0.7, Length: Impact),
        new(Impact, SoundEffect.Thud),
    ];

    protected override void Update(double dt)
    {
    }

    public override void Draw(DrawingContext dc)
    {
        double t = Elapsed;
        double scale, opacity;
        if (t < Impact)
        {
            double p = t / Impact;
            scale = 2.6 - 1.6 * p * p; // drops faster and faster
            opacity = 0.2 + 0.7 * p;
        }
        else
        {
            scale = 1 - 0.04 * Math.Sin(Math.Min((t - Impact) / 0.12, 1) * Math.PI); // squash on impact
            opacity = 0.9;
        }

        double fadeStart = Duration - 0.6;
        if (t > fadeStart)
        {
            double q = (t - fadeStart) / 0.6;
            opacity *= 1 - q;
            scale += 0.05 * q;
        }

        double shakeX = 0, shakeY = 0;
        if (t is >= Impact and < Impact + 0.3)
        {
            double k = 1 - (t - Impact) / 0.3;
            shakeX = Math.Sin(t * 95) * 7 * Scale * k;
            shakeY = Math.Cos(t * 80) * 4 * Scale * k;
        }

        var m = Matrix.Identity;
        m.Scale(scale * _fit, scale * _fit);
        m.Rotate(-11);
        m.Translate(Focus.X + shakeX, Focus.Y + shakeY);
        dc.PushTransform(new MatrixTransform(m));
        dc.PushOpacity(opacity);
        dc.PushOpacityMask(_texture);
        dc.DrawDrawing(_stamp);
        dc.Pop();
        if (t >= Impact)
        {
            foreach (var (at, radius) in _splats) dc.DrawEllipse(_ink, null, at, radius, radius);
        }
        dc.Pop();
        dc.Pop();
    }

    private static string Shorten(string? caption)
    {
        var text = (caption ?? "").Trim().ToUpperInvariant();
        return text.Length <= 32 ? text : text[..31].TrimEnd() + "…";
    }

    /// <summary>A worn-ink texture: mostly solid, with small specks and scratches where the ink didn't take.</summary>
    private ImageBrush BuildTexture()
    {
        const int w = 240, h = 120;
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            byte a = (byte)(225 + Random.Next(31));
            pixels[i * 4 + 3] = a;
            pixels[i * 4 + 0] = pixels[i * 4 + 1] = pixels[i * 4 + 2] = a; // premultiplied white
        }

        void Clear(int cx, int cy, double radius, byte alpha)
        {
            int r = (int)Math.Ceiling(radius);
            for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > radius * radius) continue;
                int i = (y * w + x) * 4;
                byte a = Math.Min(pixels[i + 3], alpha);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = a;
            }
        }

        for (int i = 0; i < 260; i++) Clear(Random.Next(w), Random.Next(h), Range(0.4, 1.6), (byte)Random.Next(0, 90));
        for (int i = 0; i < 6; i++)
        {
            // Faint scratches.
            int x = Random.Next(w), y = Random.Next(h);
            double dx = Range(-1, 1), dy = Range(-0.3, 0.3);
            for (int step = 0; step < 40; step++) Clear((int)(x + dx * step), (int)(y + dy * step), 0.7, 120);
        }

        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }
}

/// <summary>A bunch of balloons floats up from the bottom of the screen, swaying on their strings.</summary>
internal sealed class BalloonsCelebration : Celebration
{
    private sealed class Balloon
    {
        public double X, Y, Speed, Sway, SwaySpeed, SwayAmount, Size, Delay;
        public Drawing Body = null!;
    }

    private static readonly Color[] BalloonColors =
    [
        Color.FromRgb(0xE6, 0x39, 0x46), Color.FromRgb(0x3A, 0x86, 0xFF), Color.FromRgb(0xFF, 0xC3, 0x3D),
        Color.FromRgb(0x06, 0xC1, 0x8F), Color.FromRgb(0x9B, 0x5D, 0xE5), Color.FromRgb(0xF7, 0x7F, 0x00),
        Color.FromRgb(0xF1, 0x5B, 0xB5),
    ];

    private readonly List<Balloon> _balloons = [];
    private readonly Pen _string = Festive.Pen(Festive.Brush(Color.FromArgb(170, 0x70, 0x70, 0x78)), 1.4);

    public BalloonsCelebration(Size area, Point focus, int seed) : base(area, focus, seed)
    {
        double w = area.Width, h = area.Height;
        var bodies = BalloonColors.Select(BuildBody).ToArray();
        int count = (int)Math.Clamp(w / 140, Math.Min(10, w / 45), 20); // fewer balloons in a small window
        for (int i = 0; i < count; i++)
        {
            double size = Range(62, 86) * Scale;
            _balloons.Add(new Balloon
            {
                X = (i + Range(0.2, 0.8)) / count * w,
                Y = h + size * 0.7 + Range(0, 0.2) * h,
                Speed = Range(0.36, 0.52) * h,
                Sway = Range(0, Math.PI * 2),
                SwaySpeed = Range(1.4, 2.4),
                SwayAmount = Range(10, 26) * Scale,
                Size = size,
                Delay = Range(0, 0.9),
                Body = bodies[i % bodies.Length],
            });
        }
        // Shuffle colours so neighbours differ but it doesn't look like a pattern.
        for (int i = _balloons.Count - 1; i > 0; i--)
        {
            int j = Random.Next(i + 1);
            (_balloons[i].Body, _balloons[j].Body) = (_balloons[j].Body, _balloons[i].Body);
        }
    }

    public override double Duration => 5.0;

    // A cheerful rising arpeggio (C, E, G, C) as the balloons float up, then a little sparkle.
    public override IEnumerable<SoundCue> SoundCues() =>
    [
        new(0.05, SoundEffect.Whoosh, Volume: 0.35, Length: 0.9),
        new(0.15, SoundEffect.Chime, Volume: 0.8),
        new(0.3, SoundEffect.Chime, Volume: 0.8, Pitch: SoundCue.Semitones(4)),
        new(0.45, SoundEffect.Chime, Volume: 0.8, Pitch: SoundCue.Semitones(7)),
        new(0.6, SoundEffect.Chime, Volume: 0.9, Pitch: SoundCue.Semitones(12)),
        new(0.75, SoundEffect.Sparkle, Volume: 0.7, Length: 1.2),
    ];

    protected override void Update(double dt)
    {
        foreach (var b in _balloons)
        {
            if (Elapsed < b.Delay) continue;
            b.Y -= b.Speed * dt;
            b.Sway += b.SwaySpeed * dt;
        }
    }

    public override void Draw(DrawingContext dc)
    {
        dc.PushOpacity(EndFade(0.6));
        foreach (var b in _balloons)
        {
            if (Elapsed < b.Delay || b.Y < -b.Size * 3) continue;
            double unit = b.Size / 100;
            double x = b.X + Math.Sin(b.Sway) * b.SwayAmount;
            double lean = Math.Cos(b.Sway) * 7;

            var m = Matrix.Identity;
            m.Scale(unit, unit);
            m.Rotate(lean);
            m.Translate(x, b.Y);
            dc.PushTransform(new MatrixTransform(m));

            // The string trails below the knot, waving gently.
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(new Point(0, 72), false, false);
                for (int k = 1; k <= 8; k++)
                {
                    double y = 72 + k * 20;
                    double wave = Math.Sin(b.Sway * 1.7 + k * 0.9) * (3 + k * 1.2);
                    g.LineTo(new Point(wave, y), true, true);
                }
            }
            line.Freeze();
            dc.DrawGeometry(null, _string, line);
            dc.DrawDrawing(b.Body);
            dc.Pop();
        }
        dc.Pop();
    }

    /// <summary>A balloon 100 units wide, centred on (0, 0), with its knot at the bottom.</summary>
    private static Drawing BuildBody(Color color)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var fill = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.32, 0.28),
                Center = new Point(0.4, 0.36),
                RadiusX = 0.78,
                RadiusY = 0.78,
                GradientStops =
                {
                    new GradientStop(Festive.Lighten(color, 0.55), 0),
                    new GradientStop(color, 0.5),
                    new GradientStop(Festive.Darken(color, 0.3), 1),
                },
            };
            var knot = new StreamGeometry();
            using (var g = knot.Open())
            {
                g.BeginFigure(new Point(0, 58), true, true);
                g.LineTo(new Point(-8, 73), true, true);
                g.LineTo(new Point(8, 73), true, true);
            }
            dc.DrawGeometry(Festive.Brush(Festive.Darken(color, 0.25)), null, knot);
            dc.DrawEllipse(fill, null, new Point(0, 0), 50, 61);

            dc.PushTransform(new RotateTransform(-28, -20, -30));
            dc.DrawEllipse(Festive.Brush(Color.FromArgb(120, 255, 255, 255)), null, new Point(-20, -30), 8, 17);
            dc.Pop();
        }
        group.Freeze();
        return group;
    }
}

/// <summary>A green check mark pops up where the bill was paid, with a ripple and a few sparkles. The calmest choice.</summary>
internal sealed class CheckMarkCelebration : Celebration
{
    private static readonly Color Green = Color.FromRgb(0x22, 0xA4, 0x47);
    private readonly double _radius;
    private readonly Brush _fill;
    private readonly Brush _shadow = Festive.Brush(Color.FromArgb(60, 0, 0, 0));
    private readonly Pen _check;
    private readonly List<(double Angle, double Distance, Brush Brush, double Size)> _sparkles = [];

    public CheckMarkCelebration(Size area, Point focus, int seed) : base(area, focus, seed)
    {
        _radius = 66 * Math.Clamp(Scale, 0.8, 1.4);
        var fill = new RadialGradientBrush(Festive.Lighten(Green, 0.25), Festive.Darken(Green, 0.1))
        {
            GradientOrigin = new Point(0.4, 0.35),
            Center = new Point(0.45, 0.4),
        };
        fill.Freeze();
        _fill = fill;
        _check = Festive.Pen(Brushes.White, _radius * 0.17);

        Brush[] sparkleBrushes =
        [
            Festive.Brush(Color.FromRgb(0xFF, 0xD1, 0x4A)), Festive.Brush(Colors.White), Festive.Brush(Festive.Lighten(Green, 0.3)),
        ];
        for (int i = 0; i < 12; i++)
        {
            double angle = (i + Range(-0.25, 0.25)) / 12 * Math.PI * 2;
            _sparkles.Add((angle, Range(1.9, 2.6), sparkleBrushes[i % sparkleBrushes.Length], Range(5, 9) * Scale));
        }
    }

    public override double Duration => 2.3;

    // A two-note "ding-ding" as the check draws itself in, and a sparkle as the sparkles fly out.
    public override IEnumerable<SoundCue> SoundCues() =>
    [
        new(0.2, SoundEffect.Chime, Volume: 0.9, Pitch: SoundCue.Semitones(4)),
        new(0.36, SoundEffect.Chime, Volume: 0.9, Pitch: SoundCue.Semitones(11)),
        new(0.32, SoundEffect.Sparkle, Volume: 0.7, Length: 0.8),
    ];

    protected override void Update(double dt)
    {
    }

    public override void Draw(DrawingContext dc)
    {
        double t = Elapsed;
        double r = _radius;

        // Pop in with a small overshoot, then shrink away at the end.
        double pop = t < 0.38 ? EaseOutBack(t / 0.38) : 1;
        double fade = EndFade(0.55);
        double scale = pop * (0.9 + 0.1 * fade);

        dc.PushOpacity(fade);

        for (int ring = 0; ring < 2; ring++)
        {
            double q = (t - 0.18 - ring * 0.2) / 0.85;
            if (q is <= 0 or >= 1) continue;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(150 * (1 - q)), Green.R, Green.G, Green.B)), (5 * (1 - q) + 1) * Scale);
            dc.DrawEllipse(null, pen, Focus, r * (1 + 1.5 * q), r * (1 + 1.5 * q));
        }

        foreach (var (angle, distance, brush, size) in _sparkles)
        {
            double q = (t - 0.3) / 0.8;
            if (q is <= 0 or >= 1) continue;
            double travel = 1 - Math.Pow(1 - q, 3);
            var at = new Point(Focus.X + Math.Cos(angle) * r * (1 + (distance - 1) * travel),
                               Focus.Y + Math.Sin(angle) * r * (1 + (distance - 1) * travel));
            double s = size * Math.Sin(q * Math.PI);
            dc.PushTransform(new RotateTransform(q * 120, at.X, at.Y));
            dc.DrawEllipse(brush, null, at, s, s * 0.22);
            dc.DrawEllipse(brush, null, at, s * 0.22, s);
            dc.Pop();
        }

        dc.PushTransform(new ScaleTransform(scale, scale, Focus.X, Focus.Y));
        dc.DrawEllipse(_shadow, null, new Point(Focus.X, Focus.Y + r * 0.07), r * 1.02, r * 1.02);
        dc.DrawEllipse(_fill, null, Focus, r, r);

        // The check draws itself in.
        double progress = Math.Clamp((t - 0.2) / 0.3, 0, 1);
        if (progress > 0)
        {
            var a = new Point(Focus.X - r * 0.42, Focus.Y + r * 0.02);
            var b = new Point(Focus.X - r * 0.12, Focus.Y + r * 0.32);
            var c = new Point(Focus.X + r * 0.45, Focus.Y - r * 0.3);
            double first = (b - a).Length, second = (c - b).Length;
            double drawn = progress * (first + second);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(a, false, false);
                if (drawn <= first) g.LineTo(a + (b - a) * (drawn / first), true, true);
                else
                {
                    g.LineTo(b, true, true);
                    g.LineTo(b + (c - b) * ((drawn - first) / second), true, true);
                }
            }
            geometry.Freeze();
            dc.DrawGeometry(null, _check, geometry);
        }
        dc.Pop();
        dc.Pop();
    }

    private static double EaseOutBack(double p)
    {
        const double c1 = 1.9, c3 = c1 + 1;
        return 1 + c3 * Math.Pow(p - 1, 3) + c1 * Math.Pow(p - 1, 2);
    }
}

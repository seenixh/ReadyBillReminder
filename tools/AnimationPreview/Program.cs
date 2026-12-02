using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BillReminder.App.Celebrations;
using BillReminder.Core;

namespace AnimationPreview;

/// <summary>
/// Plays each paid animation off screen at 60 frames a second and saves a sheet of snapshots per animation,
/// drawn over a desktop-like background, plus the average time it took to draw a frame.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("Usage: AnimationPreview <output folder> [width] [height]");
            return 1;
        }

        var output = Directory.CreateDirectory(args[0]).FullName;
        double width = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 1280;
        double height = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 696;
        var area = new Size(width, height);
        var focus = new Point(width * 0.45, height * 0.42);

        foreach (var (kind, name) in Celebration.Choices.Where(c => c.Kind != PaidAnimation.Surprise))
        {
            var celebration = Celebration.Create(kind, area, focus, "Electric bill · Dec 2, 2026", seed: 7);
            int frameCount = (int)Math.Ceiling(celebration.Duration * 60);
            var snapshots = Enumerable.Range(1, 8).Select(i => celebration.Duration * i / 9.0).ToList();
            var frames = new List<(double Time, BitmapSource Image)>();
            var drawTime = new Stopwatch();

            for (int f = 0; f < frameCount && snapshots.Count > 0; f++)
            {
                celebration.Advance(1 / 60.0);
                drawTime.Start();
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) celebration.Draw(dc);
                drawTime.Stop();

                if (celebration.Elapsed + 1e-9 < snapshots[0]) continue;
                snapshots.RemoveAt(0);
                frames.Add((celebration.Elapsed, Render(celebration, area)));
            }

            var sheet = Path.Combine(output, $"{kind}.png");
            SaveSheet(frames, area, sheet, name);
            Console.WriteLine($"{name,-12} {celebration.Duration:0.0} s, {frameCount} frames, " +
                              $"{drawTime.Elapsed.TotalMilliseconds / frameCount:0.00} ms to build a frame -> {sheet}");
        }
        return 0;
    }

    private static BitmapSource Render(Celebration celebration, Size area)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Something like a desktop with a window on it, so transparency and contrast can be judged.
            var sky = new LinearGradientBrush(Color.FromRgb(0x2B, 0x4C, 0x7E), Color.FromRgb(0x8F, 0xB3, 0xD9), 90);
            dc.DrawRectangle(sky, null, new Rect(area));
            var window = new Rect(area.Width * 0.25, area.Height * 0.22, area.Width * 0.4, area.Height * 0.42);
            dc.DrawRectangle(Brushes.WhiteSmoke, new Pen(Brushes.Gray, 1), window);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(window.X, window.Y, window.Width, 32));
            celebration.Draw(dc);
        }
        var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void SaveSheet(List<(double Time, BitmapSource Image)> frames, Size area, string path, string title)
    {
        const int columns = 4;
        const double scale = 0.42;
        double cellW = area.Width * scale, cellH = area.Height * scale;
        int rows = (int)Math.Ceiling(frames.Count / (double)columns);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, cellW * columns, cellH * rows + 30));
            dc.DrawText(Label(title, 16), new Point(8, 5));
            for (int i = 0; i < frames.Count; i++)
            {
                var cell = new Rect(i % columns * cellW, 30 + i / columns * cellH, cellW, cellH);
                dc.DrawImage(frames[i].Image, cell);
                dc.DrawRectangle(null, new Pen(Brushes.White, 2), cell);
                dc.DrawText(Label($"{frames[i].Time:0.00} s", 12), new Point(cell.X + 6, cell.Y + 4));
            }
        }
        var bitmap = new RenderTargetBitmap((int)(cellW * columns), (int)(cellH * rows + 30), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static FormattedText Label(string text, double size) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), size,
            Brushes.Black, 1.0);
}

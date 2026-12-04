using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using BillReminder.App.Services;
using BillReminder.Core;

// Usage:
//   preview <out.png> [blue|blackgold]   sheet comparing every design at every size, normal and glowing
//   current <out.png>                    the app's current icon at every size, on light and dark taskbars
//   ico <out.ico>                        program icon (16–256 px) in the app's current design and colors

if (args.Length >= 2 && args[0] == "preview")
{
    var colors = args.Length >= 3 && args[2].Equals("blackgold", StringComparison.OrdinalIgnoreCase)
        ? IconFactory.BlackGold : IconFactory.Blue;
    WritePreview(args[1], colors);
}
else if (args.Length >= 2 && args[0] == "current")
{
    WriteCurrent(args[1]);
}
else if (args.Length >= 2 && args[0] == "ico")
{
    WriteIco(args[1], IconFactory.CurrentDesign, IconFactory.CurrentColors);
}
else
{
    Console.WriteLine("usage: preview <out.png> [blue|blackgold] | current <out.png> | ico <out.ico>");
    return 1;
}
return 0;

static void WritePreview(string path, IconColors colors)
{
    var designs = new (IconDesign Design, string Label)[]
    {
        (IconDesign.GoldCalendar, "Current: gold calendar"),
        (IconDesign.GoldBell, "Gold bell"),
        (IconDesign.Dollar, "Original: $ tile"),
        (IconDesign.CalendarDollar, "1  Calendar + $"),
        (IconDesign.BellDollar, "2  Bell + $ coin"),
        (IconDesign.ReceiptCheck, "3  Bill + paid check"),
        (IconDesign.CalendarCheck, "4  Calendar + check"),
    };
    int[] sizes = [128, 64, 48, 32, 24, 16];

    const int rowHeight = 170, labelWidth = 230, gap = 22;
    int width = labelWidth + sizes.Sum() + gap * sizes.Length + 330;
    int height = 70 + rowHeight * designs.Length;

    using var sheet = new Bitmap(width, height, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(sheet);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    g.Clear(Color.FromArgb(0xF3, 0xF4, 0xF6));

    using var titleFont = new Font("Segoe UI", 15f, FontStyle.Bold);
    using var labelFont = new Font("Segoe UI", 13f, FontStyle.Bold);
    using var smallFont = new Font("Segoe UI", 9f);
    using var ink = new SolidBrush(Color.FromArgb(0x11, 0x18, 0x27));
    using var muted = new SolidBrush(Color.FromArgb(0x6B, 0x72, 0x80));
    using var dark = new SolidBrush(Color.FromArgb(0x20, 0x22, 0x26));

    g.DrawString("Bill Reminder icon options", titleFont, ink, 20, 18);
    int headerX = labelWidth;
    foreach (var size in sizes)
    {
        g.DrawString($"{size}px", smallFont, muted, headerX, 50);
        headerX += size + gap;
    }
    g.DrawString("tray on dark taskbar · due · overdue (16 & 24 px)", smallFont, muted, headerX, 50);

    for (int row = 0; row < designs.Length; row++)
    {
        var (design, label) = designs[row];
        int top = 70 + row * rowHeight;
        g.DrawString(label, labelFont, ink, 20, top + 50);

        int x = labelWidth;
        foreach (var size in sizes)
        {
            using var icon = IconFactory.Render(size, design, colors);
            g.DrawImage(icon, x, top + (128 - size) / 2 + 10, size, size);
            x += size + gap;
        }

        // Tray preview on a dark taskbar strip: normal, due (glowing), overdue (glowing).
        g.FillRectangle(dark, x, top + 30, 300, 90);
        int tx = x + 16;
        foreach (var tile in new[]
                 {
                     colors,
                     IconFactory.GlowColors(GlowLevel.Due, 0.6, design),
                     IconFactory.GlowColors(GlowLevel.Overdue, 0.6, design),
                 })
        {
            using var small = IconFactory.Render(16, design, tile);
            using var medium = IconFactory.Render(24, design, tile);
            g.DrawImage(small, tx, top + 66, 16, 16);
            g.DrawImage(medium, tx + 26, top + 62, 24, 24);
            tx += 94;
        }
    }

    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    sheet.Save(path, ImageFormat.Png);
    Console.WriteLine($"Wrote {Path.GetFullPath(path)}");
}

static void WriteCurrent(string path)
{
    int[] sizes = [256, 128, 64, 48, 32, 24, 20, 16];
    int width = sizes.Sum() + 30 * sizes.Length + 40;
    using var sheet = new Bitmap(width, 520, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(sheet);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    g.Clear(Color.FromArgb(0xF3, 0xF4, 0xF6));
    using var font = new Font("Segoe UI", 10f);
    using var muted = new SolidBrush(Color.FromArgb(0x6B, 0x72, 0x80));

    int x = 20;
    foreach (var size in sizes)
    {
        using var icon = IconFactory.Render(size, IconFactory.CurrentDesign, IconFactory.CurrentColors);
        g.DrawImage(icon, x, 20 + (256 - size), size, size);
        g.DrawString($"{size}px", font, muted, x, 285);
        x += size + 30;
    }

    // Tray strips: dark and light taskbars, each with normal, due and overdue at 16/20/24 px.
    var strips = new[] { (Color.FromArgb(0x20, 0x20, 0x20), "dark taskbar"), (Color.FromArgb(0xEE, 0xEE, 0xEE), "light taskbar") };
    int sy = 320;
    foreach (var (background, label) in strips)
    {
        using var bg = new SolidBrush(background);
        g.FillRectangle(bg, 20, sy, 560, 80);
        g.DrawString(label + ": normal · due · overdue", font, muted, 600, sy + 30);
        int tx = 40;
        foreach (var colors in new[] { IconFactory.CurrentColors, IconFactory.GlowColors(GlowLevel.Due, 0.6), IconFactory.GlowColors(GlowLevel.Overdue, 0.6) })
        {
            foreach (var size in new[] { 16, 20, 24 })
            {
                using var icon = IconFactory.Render(size, IconFactory.CurrentDesign, colors);
                g.DrawImage(icon, tx, sy + 40 - size / 2, size, size);
                tx += size + 14;
            }
            tx += 60;
        }
        sy += 95;
    }

    sheet.Save(path, ImageFormat.Png);
    Console.WriteLine($"Wrote {Path.GetFullPath(path)}");
}

static void WriteIco(string path, IconDesign design, IconColors colors)
{
    int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    var images = new List<(int Size, byte[] Bytes)>();
    foreach (var size in sizes)
    {
        using var bitmap = IconFactory.Render(size, design, colors);
        images.Add((size, size <= 64 ? DibBytes(bitmap) : PngBytes(bitmap)));
    }

    using var output = new MemoryStream();
    using (var w = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true))
    {
        w.Write((short)0);
        w.Write((short)1);
        w.Write((short)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, bytes) in images)
        {
            byte dim = (byte)(size >= 256 ? 0 : size);
            w.Write(dim);
            w.Write(dim);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((short)1);
            w.Write((short)32);
            w.Write(bytes.Length);
            w.Write(offset);
            offset += bytes.Length;
        }
        foreach (var (_, bytes) in images) w.Write(bytes);
    }

    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    File.WriteAllBytes(path, output.ToArray());
    Console.WriteLine($"Wrote {Path.GetFullPath(path)} ({design})");
}

static byte[] PngBytes(Bitmap bitmap)
{
    using var stream = new MemoryStream();
    bitmap.Save(stream, ImageFormat.Png);
    return stream.ToArray();
}

// Classic 32-bit DIB icon image: header, bottom-up BGRA pixels, then an (unused) 1-bit AND mask.
static byte[] DibBytes(Bitmap bitmap)
{
    int size = bitmap.Width;
    var data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    var pixels = new byte[data.Stride * size];
    System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
    int stride = data.Stride;
    bitmap.UnlockBits(data);

    int maskStride = (size + 31) / 32 * 4;
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream);
    w.Write(40);
    w.Write(size);
    w.Write(size * 2);
    w.Write((short)1);
    w.Write((short)32);
    w.Write(0);
    w.Write(size * size * 4 + maskStride * size);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    for (int row = size - 1; row >= 0; row--) w.Write(pixels, row * stride, size * 4);
    w.Write(new byte[maskStride * size]);
    return stream.ToArray();
}

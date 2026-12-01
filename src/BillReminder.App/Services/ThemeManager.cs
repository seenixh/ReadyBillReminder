using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BillReminder.Core;

namespace BillReminder.App.Services;

/// <summary>A theme: a light or dark base for the standard controls plus every color the app uses.</summary>
internal sealed record ThemePalette(AppTheme Theme, string DisplayName, bool IsDark, IReadOnlyDictionary<string, Color> Colors);

/// <summary>
/// Switches themes at runtime. Every color in the app is a DynamicResource looked up by key, so replacing the
/// palette dictionary recolors all open windows immediately. The standard controls (text boxes, drop-downs,
/// calendar, menus) switch between the light and dark Windows 11 styles.
/// </summary>
internal static class ThemeManager
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;

    private static ResourceDictionary? _palette;

    public static ThemePalette Current { get; private set; } = ThemePalettes.For(AppTheme.Light);

    /// <summary>Raised after a theme has been applied (lists rebuild so their colors update).</summary>
    public static event Action? ThemeChanged;

    public static void Initialize(AppTheme theme)
    {
        // Color each window's title bar to match the theme as soon as it appears.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => ApplyWindowChrome((Window)sender)));
        Apply(theme);
    }

    public static void Apply(AppTheme theme)
    {
        var palette = ThemePalettes.For(theme);
        var merged = Application.Current.Resources.MergedDictionaries;

        // Light or dark Windows 11 styles for the standard controls. WPF's own theme mode is the supported
        // way to switch these while windows are open (swapping the style files by hand leaves existing
        // check boxes and drop-downs in the old colors).
#pragma warning disable WPF0001 // ThemeMode is marked experimental but is the documented runtime switch.
        var mode = palette.IsDark ? ThemeMode.Dark : ThemeMode.Light;
        if (Application.Current.ThemeMode != mode) Application.Current.ThemeMode = mode;
#pragma warning restore WPF0001

        // This theme's colors, placed after the control styles so they win any shared key (like the accent).
        var brushes = new ResourceDictionary();
        foreach (var (key, color) in palette.Colors) brushes[key] = Frozen(color);
        AddAccentOverrides(brushes, palette.Colors["Accent"]);
        if (_palette is not null) merged.Remove(_palette);
        int stylesIndex = merged.ToList().FindIndex(d => d.Source?.OriginalString.EndsWith("Theme.xaml", StringComparison.OrdinalIgnoreCase) == true);
        merged.Insert(stylesIndex >= 0 ? stylesIndex : merged.Count, brushes);
        _palette = brushes;

        Current = palette;
        foreach (Window window in Application.Current.Windows) ApplyWindowChrome(window);
        ThemeChanged?.Invoke();
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// The standard controls normally use the Windows accent color (for check boxes, focus underlines, the
    /// selected calendar day). Override it with the theme's own accent so everything matches.
    /// </summary>
    private static void AddAccentOverrides(ResourceDictionary dict, Color accent)
    {
        static Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));

        var shades = new (string Name, ResourceKey ColorKey, ResourceKey BrushKey, Color Color)[]
        {
            ("SystemAccentColor", SystemColors.AccentColorKey, SystemColors.AccentColorBrushKey, accent),
            ("SystemAccentColorLight1", SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight1BrushKey, Mix(accent, Colors.White, 0.2)),
            ("SystemAccentColorLight2", SystemColors.AccentColorLight2Key, SystemColors.AccentColorLight2BrushKey, Mix(accent, Colors.White, 0.4)),
            ("SystemAccentColorLight3", SystemColors.AccentColorLight3Key, SystemColors.AccentColorLight3BrushKey, Mix(accent, Colors.White, 0.6)),
            ("SystemAccentColorDark1", SystemColors.AccentColorDark1Key, SystemColors.AccentColorDark1BrushKey, Mix(accent, Colors.Black, 0.2)),
            ("SystemAccentColorDark2", SystemColors.AccentColorDark2Key, SystemColors.AccentColorDark2BrushKey, Mix(accent, Colors.Black, 0.4)),
            ("SystemAccentColorDark3", SystemColors.AccentColorDark3Key, SystemColors.AccentColorDark3BrushKey, Mix(accent, Colors.Black, 0.6)),
        };
        foreach (var (name, colorKey, brushKey, color) in shades)
        {
            dict[name] = color;
            dict[colorKey] = color;
            dict[brushKey] = Frozen(color);
        }
    }

    /// <summary>Colors the title bar (Windows 11) and switches it to dark mode for dark themes.</summary>
    public static void ApplyWindowChrome(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        try
        {
            int dark = Current.IsDark ? 1 : 0;
            DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
            int caption = ToColorRef(Current.Colors["WindowBg"]);
            DwmSetWindowAttribute(handle, DwmCaptionColor, ref caption, sizeof(int));
            int text = ToColorRef(Current.Colors["TextPrimary"]);
            DwmSetWindowAttribute(handle, DwmTextColor, ref text, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows: keep the standard title bar.
        }
    }

    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal static class ThemePalettes
{
    public static readonly IReadOnlyList<ThemePalette> All =
    [
        Build(AppTheme.Light, "Light", false, new()
        {
            ["WindowBg"] = "#F1F3F6", ["CardBg"] = "#FFFFFF", ["CardBorder"] = "#E3E6EB", ["GridLine"] = "#E8EBEF",
            ["TextPrimary"] = "#111827", ["TextSecondary"] = "#4B5563", ["TextMuted"] = "#9CA3AF",
            ["Accent"] = "#2563EB", ["OnAccent"] = "#FFFFFF", ["AccentSoft"] = "#E0ECFF",
            ["HoverBg"] = "#F3F4F6", ["SelectedBg"] = "#EAF2FF", ["TodayCellBg"] = "#F3F8FF", ["OtherMonthCellBg"] = "#FAFBFC",
            ["ButtonBg"] = "#FFFFFF", ["ButtonBorder"] = "#CDD2DA", ["HoverOverlay"] = "#000000",
            ["SuccessBg"] = "#16A34A", ["OnSuccess"] = "#FFFFFF", ["DangerFg"] = "#B91C1C", ["DangerBorder"] = "#F3B4B4",
            ["PopupBorder"] = "#F59E0B", ["AlertIcon"] = "#D97706", ["SplitterGrip"] = "#C9CED6",
            ["OverdueFg"] = "#B91C1C", ["OverdueBg"] = "#FDE4E4", ["DueTodayFg"] = "#C2410C", ["DueTodayBg"] = "#FFEBD6",
            ["RemindFg"] = "#A15C07", ["RemindBg"] = "#FEF4C7", ["UpcomingFg"] = "#1E40AF", ["UpcomingBg"] = "#DCE8FF",
            ["ProjectedFg"] = "#475569", ["ProjectedBg"] = "#EEF1F5", ["PaidFg"] = "#15803D", ["PaidBg"] = "#DCF5E3",
            ["UnpaidDot"] = "#2563EB", ["PaidDot"] = "#111111",
        }),
        Build(AppTheme.LightGrey, "Light grey", false, new()
        {
            ["WindowBg"] = "#D9DCE1", ["CardBg"] = "#EAECEF", ["CardBorder"] = "#C6CAD1", ["GridLine"] = "#D0D4DA",
            ["TextPrimary"] = "#1B1F24", ["TextSecondary"] = "#454C56", ["TextMuted"] = "#899099",
            ["Accent"] = "#2563EB", ["OnAccent"] = "#FFFFFF", ["AccentSoft"] = "#D2DCEF",
            ["HoverBg"] = "#DFE2E6", ["SelectedBg"] = "#D3DDEE", ["TodayCellBg"] = "#DCE5F2", ["OtherMonthCellBg"] = "#E1E3E7",
            ["ButtonBg"] = "#F4F5F7", ["ButtonBorder"] = "#BBC0C8", ["HoverOverlay"] = "#000000",
            ["SuccessBg"] = "#16A34A", ["OnSuccess"] = "#FFFFFF", ["DangerFg"] = "#B91C1C", ["DangerBorder"] = "#E2A3A3",
            ["PopupBorder"] = "#F59E0B", ["AlertIcon"] = "#D97706", ["SplitterGrip"] = "#AEB4BC",
            ["OverdueFg"] = "#B01818", ["OverdueBg"] = "#F4D6D6", ["DueTodayFg"] = "#B23C0A", ["DueTodayBg"] = "#F5DEC7",
            ["RemindFg"] = "#8F5206", ["RemindBg"] = "#F1E6B6", ["UpcomingFg"] = "#1E3C9E", ["UpcomingBg"] = "#D0DBF1",
            ["ProjectedFg"] = "#454C56", ["ProjectedBg"] = "#DDE0E5", ["PaidFg"] = "#13733A", ["PaidBg"] = "#CEE9D6",
            ["UnpaidDot"] = "#2563EB", ["PaidDot"] = "#111111",
        }),
        Build(AppTheme.MediumGrey, "Medium grey", false, new()
        {
            ["WindowBg"] = "#9EA3AA", ["CardBg"] = "#B8BCC2", ["CardBorder"] = "#8C9199", ["GridLine"] = "#A4A9B0",
            ["TextPrimary"] = "#0E1115", ["TextSecondary"] = "#2A3039", ["TextMuted"] = "#58606A",
            ["Accent"] = "#1D4ED8", ["OnAccent"] = "#FFFFFF", ["AccentSoft"] = "#A7B6D0",
            ["HoverBg"] = "#ACB1B7", ["SelectedBg"] = "#A3B3CD", ["TodayCellBg"] = "#AAB8CF", ["OtherMonthCellBg"] = "#AFB3B9",
            ["ButtonBg"] = "#CCCFD4", ["ButtonBorder"] = "#84898F", ["HoverOverlay"] = "#000000",
            ["SuccessBg"] = "#15803D", ["OnSuccess"] = "#FFFFFF", ["DangerFg"] = "#8F1414", ["DangerBorder"] = "#A86A6A",
            ["PopupBorder"] = "#D97706", ["AlertIcon"] = "#B45309", ["SplitterGrip"] = "#7C828A",
            ["OverdueFg"] = "#8F1414", ["OverdueBg"] = "#E2B4B4", ["DueTodayFg"] = "#8A3108", ["DueTodayBg"] = "#E4C09F",
            ["RemindFg"] = "#6B4A04", ["RemindBg"] = "#DECE8E", ["UpcomingFg"] = "#1B347F", ["UpcomingBg"] = "#B1C1E1",
            ["ProjectedFg"] = "#2A3039", ["ProjectedBg"] = "#A8ADB4", ["PaidFg"] = "#0F5A2B", ["PaidBg"] = "#A9D4B6",
            ["UnpaidDot"] = "#1D4ED8", ["PaidDot"] = "#000000",
        }),
        Build(AppTheme.DarkGrey, "Dark grey", true, new()
        {
            ["WindowBg"] = "#2B2D31", ["CardBg"] = "#36393F", ["CardBorder"] = "#474A51", ["GridLine"] = "#42454C",
            ["TextPrimary"] = "#E8EAED", ["TextSecondary"] = "#B4B8BF", ["TextMuted"] = "#80858E",
            ["Accent"] = "#4C8DFF", ["OnAccent"] = "#FFFFFF", ["AccentSoft"] = "#2D3A52",
            ["HoverBg"] = "#3F4249", ["SelectedBg"] = "#33466A", ["TodayCellBg"] = "#34405A", ["OtherMonthCellBg"] = "#313338",
            ["ButtonBg"] = "#40444B", ["ButtonBorder"] = "#565A62", ["HoverOverlay"] = "#FFFFFF",
            ["SuccessBg"] = "#1F9D52", ["OnSuccess"] = "#FFFFFF", ["DangerFg"] = "#FF8A8A", ["DangerBorder"] = "#7A3A3A",
            ["PopupBorder"] = "#F59E0B", ["AlertIcon"] = "#FBBF24", ["SplitterGrip"] = "#5A5E66",
            ["OverdueFg"] = "#FF9C9C", ["OverdueBg"] = "#5A2A2D", ["DueTodayFg"] = "#FFB77A", ["DueTodayBg"] = "#5A3A22",
            ["RemindFg"] = "#F2D36B", ["RemindBg"] = "#524720", ["UpcomingFg"] = "#A5C3FF", ["UpcomingBg"] = "#2E4166",
            ["ProjectedFg"] = "#B4B8BF", ["ProjectedBg"] = "#42454C", ["PaidFg"] = "#8BE0A9", ["PaidBg"] = "#25503A",
            ["UnpaidDot"] = "#5B9BFF", ["PaidDot"] = "#F1F2F4",
        }),
        Build(AppTheme.Dark, "Dark", true, new()
        {
            ["WindowBg"] = "#111214", ["CardBg"] = "#1B1C1F", ["CardBorder"] = "#2B2D31", ["GridLine"] = "#26282C",
            ["TextPrimary"] = "#F1F2F4", ["TextSecondary"] = "#A9ADB4", ["TextMuted"] = "#6C7079",
            ["Accent"] = "#3B82F6", ["OnAccent"] = "#FFFFFF", ["AccentSoft"] = "#1A2740",
            ["HoverBg"] = "#24262A", ["SelectedBg"] = "#1E3354", ["TodayCellBg"] = "#182338", ["OtherMonthCellBg"] = "#16171A",
            ["ButtonBg"] = "#25272B", ["ButtonBorder"] = "#3A3D42", ["HoverOverlay"] = "#FFFFFF",
            ["SuccessBg"] = "#16A34A", ["OnSuccess"] = "#FFFFFF", ["DangerFg"] = "#FF8080", ["DangerBorder"] = "#6B2C2C",
            ["PopupBorder"] = "#F59E0B", ["AlertIcon"] = "#FBBF24", ["SplitterGrip"] = "#3E4147",
            ["OverdueFg"] = "#FF8F8F", ["OverdueBg"] = "#46191C", ["DueTodayFg"] = "#FFAE6B", ["DueTodayBg"] = "#47290F",
            ["RemindFg"] = "#EBCB5C", ["RemindBg"] = "#40350F", ["UpcomingFg"] = "#8FB4FF", ["UpcomingBg"] = "#1A2C4F",
            ["ProjectedFg"] = "#A9ADB4", ["ProjectedBg"] = "#26282C", ["PaidFg"] = "#7CD89C", ["PaidBg"] = "#153823",
            ["UnpaidDot"] = "#4C8DFF", ["PaidDot"] = "#F1F2F4",
        }),
        // Based on the black-and-gold mixer photo: black panels, gold lettering and outlines,
        // dark olive buttons, bright gold for the selected/primary item.
        Build(AppTheme.BlackGold, "Black & gold", true, new()
        {
            ["WindowBg"] = "#050505", ["CardBg"] = "#121212", ["CardBorder"] = "#4A3C0A", ["GridLine"] = "#2C2510",
            ["TextPrimary"] = "#F7C51E", ["TextSecondary"] = "#C9A12A", ["TextMuted"] = "#7C6524",
            ["Accent"] = "#FFC107", ["OnAccent"] = "#000000", ["AccentSoft"] = "#262006",
            ["HoverBg"] = "#1E190A", ["SelectedBg"] = "#33290A", ["TodayCellBg"] = "#211B06", ["OtherMonthCellBg"] = "#0C0C0C",
            ["ButtonBg"] = "#2E2605", ["ButtonBorder"] = "#B8920A", ["HoverOverlay"] = "#FFC107",
            ["SuccessBg"] = "#FFC107", ["OnSuccess"] = "#000000", ["DangerFg"] = "#FF6B5B", ["DangerBorder"] = "#7A2A22",
            ["PopupBorder"] = "#FFC107", ["AlertIcon"] = "#FFC107", ["SplitterGrip"] = "#6E5A12",
            ["OverdueFg"] = "#FF6B5B", ["OverdueBg"] = "#3A1410", ["DueTodayFg"] = "#FFA040", ["DueTodayBg"] = "#3A2408",
            ["RemindFg"] = "#FFD54A", ["RemindBg"] = "#332A06", ["UpcomingFg"] = "#F7C51E", ["UpcomingBg"] = "#2E2605",
            ["ProjectedFg"] = "#A88C2E", ["ProjectedBg"] = "#1A1708", ["PaidFg"] = "#B8D86B", ["PaidBg"] = "#1E2610",
            ["UnpaidDot"] = "#4C8DFF", ["PaidDot"] = "#F7C51E",
        }),
    ];

    public static ThemePalette For(AppTheme theme) => All.FirstOrDefault(p => p.Theme == theme) ?? All[0];

    private static ThemePalette Build(AppTheme theme, string name, bool dark, Dictionary<string, string> hex) =>
        new(theme, name, dark, hex.ToDictionary(kv => kv.Key, kv => (Color)ColorConverter.ConvertFromString(kv.Value)));
}

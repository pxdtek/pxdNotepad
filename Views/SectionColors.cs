using System.Windows;
using System.Windows.Media;
using pxdNotepad.Data;

namespace pxdNotepad.Views;

/// <summary>
/// Each section's accent color: what it is, and how the app wears it while that section is shown (tabs, buttons,
/// folder icons, title bar, and a line around the window).
/// </summary>
public static class SectionColors
{
    /// <summary>The app's own accent, shown as each theme has it.</summary>
    public const string App = "#39C5CF";

    /// <summary>Offered in a tab's menu; new sections take the first one no other section has.</summary>
    public static readonly IReadOnlyList<(string Name, string Hex)> Palette =
    [
        ("Teal", App), ("Orange", "#F5A14C"), ("Purple", "#A98BFF"), ("Green", "#4CC66A"),
        ("Pink", "#F778BA"), ("Blue", "#5B9DFF"), ("Yellow", "#E3C341"), ("Red", "#FF7B72"),
    ];

    /// <summary>
    /// A section's color. One without a color of its own gets one all the same: the first section the app's, the others
    /// the palette's next ones in an order that's the same on every PC and doesn't change when tabs are moved.
    /// </summary>
    public static string Of(Section s, IReadOnlyList<Section> all)
    {
        if (ColorPicker.TryHex(s.Color, out _)) return s.Color;
        if (s.Id is null) return App;
        var at = all.Where(x => x.Id is not null).Select(x => x.Id!).Order(StringComparer.Ordinal).ToList().IndexOf(s.Id);
        return Palette[1 + Math.Max(0, at) % (Palette.Count - 1)].Hex;
    }

    /// <summary>A color for a section that's just been made: the first in the palette that isn't taken.</summary>
    public static string Next(string id, IReadOnlyList<Section> all)
    {
        var taken = all.Where(s => s.Id != id).Select(s => Of(s, all)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, hex) in Palette)
            if (!taken.Contains(hex)) return hex;
        return Palette[1 + all.Count % (Palette.Count - 1)].Hex;
    }

    /// <summary>What the window wears: null (plain) with a single section that hasn't been given a color.</summary>
    public static string? Worn(string? section, IReadOnlyList<Section> all) =>
        all.FirstOrDefault(s => s.Id == section) is { } s && (all.Count > 1 || s.Color.Length > 0) ? Of(s, all) : null;

    /// <summary>A section's color as a brush that stands out on this theme's panels.</summary>
    public static SolidColorBrush Brush(string hex, ResourceDictionary theme) => Frozen(Bold(hex, theme));

    /// <summary>The resources that change with the section (laid over the theme's own).</summary>
    public static ResourceDictionary Resources(string? hex, ResourceDictionary theme)
    {
        var d = new ResourceDictionary();
        if (hex is null) return d;
        var accent = Shown(hex, theme);
        var bold = Bold(hex, theme);
        var dark = IsDark(theme);
        d["Accent"] = Frozen(accent);
        d["AccentText"] = Frozen(Contrast(accent, Colors.White) > Contrast(accent, Color.FromRgb(0, 16, 20)) ? Colors.White : Color.FromRgb(0, 16, 20));
        d["AccentSoft"] = Frozen(Color.FromArgb(0x1A, accent.R, accent.G, accent.B));
        d["Match"] = Frozen(Color.FromArgb(0x55, accent.R, accent.G, accent.B));
        d["Selected"] = Frozen(Mix(Of(theme, "Panel"), bold, 0.20));
        d["TitleBg"] = Frozen(Mix(Of(theme, "TitleBg"), bold, dark ? 0.18 : 0.28));
        d["TitleLine"] = Frozen(Mix(Of(theme, "TitleLine"), bold, 0.5));
        d["FrameAccent"] = Frozen(bold);
        return d;
    }

    /// <summary>The color, made lighter (dark theme) or darker (light theme) until text in it can be read.</summary>
    internal static Color Shown(string hex, ResourceDictionary theme) => Fit(hex, theme, 4);

    /// <summary>The same for lines and fills, which needn't be as strong as text: closer to the color itself.</summary>
    private static Color Bold(string hex, ResourceDictionary theme) => Fit(hex, theme, 2.4);

    private static Color Fit(string hex, ResourceDictionary theme, double contrast)
    {
        if (hex.Equals(App, StringComparison.OrdinalIgnoreCase) || !ColorPicker.TryHex(hex, out var c)) return Of(theme, "Accent");
        var bg = Of(theme, "Panel");
        var dark = IsDark(theme);
        if (!dark && Contrast(c, bg) < contrast)
        {
            // fuller before it's darker, or orange turns brown
            var (h, sat, v) = ColorPicker.ToHsv(c);
            if (sat > 0.05) c = ColorPicker.Hsv(h, Math.Min(1, sat * 1.45), v);
        }
        for (var i = 0; i < 60 && Contrast(c, bg) < contrast; i++) c = Mix(c, dark ? Colors.White : Colors.Black, 0.04);
        return c;
    }

    private static Color Of(ResourceDictionary theme, string key) => ((SolidColorBrush)theme[key]).Color;
    private static bool IsDark(ResourceDictionary theme) => Luminance(Of(theme, "EditorBg")) < 0.5;

    private static Color Mix(Color a, Color b, double part) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * part), (byte)Math.Round(a.G + (b.G - a.G) * part), (byte)Math.Round(a.B + (b.B - a.B) * part));

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static double Luminance(Color c)
    {
        static double L(byte v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    internal static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}

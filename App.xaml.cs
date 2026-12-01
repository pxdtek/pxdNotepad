using System.Windows;

namespace pxdNotepad;

public partial class App : Application
{
    /// <summary>Swaps the colour dictionary (the first merged one); everything uses DynamicResource, so it's live.</summary>
    public static void SetTheme(string theme)
    {
        var dicts = Current.Resources.MergedDictionaries;
        dicts[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/pxdNotepad;component/Themes/{(theme == "light" ? "Light" : "Dark")}.xaml") };
        if (_accent is not null) Wear(_accent);
    }

    private static string? _accent;

    /// <summary>The theme's colors, without the section's over them.</summary>
    public static ResourceDictionary Theme => Current.Resources.MergedDictionaries[0];

    /// <summary>Wears a section's accent color over the theme (null: the theme's own). True when that's a change.</summary>
    public static bool SetAccent(string? hex)
    {
        if (hex == _accent) return false;
        Wear(_accent = hex);
        return true;
    }

    private static void Wear(string? hex)
    {
        var over = Views.SectionColors.Resources(hex, Theme);
        var dicts = Current.Resources.MergedDictionaries;
        // one swap, so the window looks everything up again once
        if (dicts.Count < 3) dicts.Add(over);
        else dicts[2] = over;
    }
}

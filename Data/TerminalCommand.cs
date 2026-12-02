using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace pxdNotepad.Data;

/// <summary>
/// The pxd command (pxd.exe, the terminal editor shipped next to the app): typing "pxd note.txt" in a terminal needs
/// the app's folder on this user's PATH. It's added to (or taken off) the user's own PATH (HKEY_CURRENT_USER, no admin);
/// terminals opened afterwards find it.
/// </summary>
public static class TerminalCommand
{
    /// <summary>Where the user's environment is, under HKEY_CURRENT_USER (the self-test uses its own key).</summary>
    public static string Key { get; set; } = "Environment";

    public static string Folder => AppContext.BaseDirectory.TrimEnd('\\');
    public static bool Shipped => File.Exists(Path.Combine(Folder, "pxd.exe"));

    private static List<string> Parts(string? path) => [.. (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)];

    private static bool Same(string a, string b) =>
        string.Equals(Environment.ExpandEnvironmentVariables(a).TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static bool IsOn(string? folder = null)
    {
        folder ??= Folder;
        using var k = Registry.CurrentUser.OpenSubKey(Key);
        var path = k?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        return Parts(path).Any(p => Same(p, folder));
    }

    /// <summary>Adds the folder to the end of the user's PATH (or takes it off), keeping everything else as it was.</summary>
    public static void Set(bool on, string? folder = null)
    {
        folder ??= Folder;
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        var raw = k.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        var kind = raw is null ? RegistryValueKind.ExpandString : k.GetValueKind("Path");
        var parts = Parts(raw).Where(p => !Same(p, folder)).ToList();
        if (on) parts.Add(folder);
        k.SetValue("Path", string.Join(';', parts), kind is RegistryValueKind.String or RegistryValueKind.ExpandString ? kind : RegistryValueKind.ExpandString);
        if (Key == "Environment") Announce();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>Tells Windows (Explorer, and terminals started from it) the environment changed.</summary>
    private static void Announce()
    {
        try { SendMessageTimeout(new IntPtr(0xffff), 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "Environment", 0x0002 /* ABORTIFHUNG */, 2000, out _); }
        catch { /* the next sign-in picks it up */ }
    }
}

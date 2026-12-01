using System.Runtime.InteropServices;

namespace pxdNotepad.Data;

/// <summary>
/// Whether this copy runs as an MSIX package (the Microsoft Store version). The zip from GitHub never does. The Store
/// does the updating there, declares the file types, and gives the app a private copy of AppData that's deleted when
/// it's uninstalled (so notes aren't kept there: see AppPaths).
/// </summary>
public static class Packaged
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    private static readonly Lazy<bool> Real = new(() =>
    {
        try
        {
            var length = 0;
            return GetCurrentPackageFullName(ref length, null) is 0 or 122;   // 122: it has one, longer than 0 characters
        }
        catch
        {
            return false;
        }
    });

    /// <summary>For the self-test: how the Store version looks (null: as it really is).</summary>
    public static bool? Pretend { get; set; }

    public static bool IsPackaged => Pretend ?? Real.Value;
}

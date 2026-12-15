using pxdNotepad.Data;
using pxdStandard;

namespace pxdNotepad;

public static class AppInfo
{
    public const string Repo = "pxdtek/pxdNotepad";
    public const string Asset = @"^pxdNotepad-.*-win-x64\.zip$";
    public const string Site = "https://pxdtek.com";
    public const string Releases = "https://github.com/pxdtek/pxdNotepad/releases";
    public const string Support = "https://ko-fi.com/pxdtek";
    /// <summary>pxd support: report a problem, ask a question or suggest an idea, and follow the ticket it opens.</summary>
    public const string Feedback = "https://pxdtek.com/support";
    public const string StoreUpdates = "ms-windows-store://downloadsandupdates";

    public static Version Version => pxdUpdate.ThisVersion();

    /// <summary>1.2.3</summary>
    public static string Text(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    /// <summary>This copy can replace itself: not the Store's, and not one being built or told not to.</summary>
    public static bool UpdatesItself =>
        !Packaged.IsPackaged && Environment.GetEnvironmentVariable("PXD_NO_UPDATE") != "1"
        && Path.GetDirectoryName(Environment.ProcessPath) is { } dir
        && !dir.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) && !dir.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase);

    public static void Open(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch { /* nothing to open it with */ }
    }
}

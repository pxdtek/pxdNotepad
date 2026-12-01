using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace pxdNotepad.Data;

public static class AppPaths
{
    /// <summary>
    /// %APPDATA%\pxdNotepad, or PXDNOTEPAD_DATA (tests). The Store version: "pxd Notepad" in the user's folder, because
    /// Windows deletes a Store app's AppData when it's uninstalled, and notes mustn't go with it.
    /// </summary>
    public static string DataDir { get; set; } =
        Environment.GetEnvironmentVariable("PXDNOTEPAD_DATA") is { Length: > 0 } d
            ? d
            : Packaged.IsPackaged
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "pxd Notepad")
                : Zip;

    /// <summary>Where the zip version keeps its notes.</summary>
    public static string Zip => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "pxdNotepad");

    /// <summary>
    /// The Store version's first start: brings over the notes and settings of the zip version, if it was used here.
    /// A copy: what's there stays there. True when it brought some.
    /// </summary>
    public static bool BringOver(string from, string to)
    {
        try
        {
            if (File.Exists(Path.Combine(to, "notes.db")) || !File.Exists(Path.Combine(from, "notes.db"))) return false;
            Directory.CreateDirectory(to);
            // The database's log goes with it (the latest edits can be in there), and the database itself last: until
            // it's there, this hasn't happened.
            foreach (var f in new[] { "settings.json", "windows.json", "notes.db-wal" })
                if (File.Exists(Path.Combine(from, f))) File.Copy(Path.Combine(from, f), Path.Combine(to, f), true);
            File.Copy(Path.Combine(from, "notes.db"), Path.Combine(to, "notes.db.new"), true);
            File.Move(Path.Combine(to, "notes.db.new"), Path.Combine(to, "notes.db"));
            return true;
        }
        catch
        {
            return false;   // starts empty; the zip version still has everything
        }
    }

    public static string Database => Path.Combine(DataDir, "notes.db");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
}

public sealed class AppSettings
{
    public string Theme { get; set; } = "dark";
    public string FontFamily { get; set; } = "Segoe UI";
    public double FontSize { get; set; } = 15;
    public bool LineNumbers { get; set; }
    /// <summary>Line numbers drawn at each line's own text size (off: all at the note's normal size).</summary>
    public bool LineNumbersMatchSize { get; set; }
    public bool SpellCheck { get; set; } = true;
    public double SideWidth { get; set; } = 270;
    public bool SidebarOpen { get; set; } = true;
    /// <summary>Writing only: no sidebar, toolbar or status line, slim title bar.</summary>
    public bool Focus { get; set; }
    /// <summary>Writing mode stays on top of other windows (the pin in its title bar).</summary>
    public bool PinOnTop { get; set; }
    /// <summary>The Settings page last shown.</summary>
    public string SettingsPage { get; set; } = "look";
    /// <summary>New notes start with "Date each day's entries" on.</summary>
    public bool DailyByDefault { get; set; } = true;
    /// <summary>A thin outline around blurred text, so it's easy to spot in a long note.</summary>
    public bool BlurOutline { get; set; } = true;
    /// <summary>Web links shown as a short bubble ("icy-veins.com..."); the note keeps the whole address.</summary>
    public bool ShortLinks { get; set; } = true;
    /// <summary>A quiet line at the bottom when a newer version comes out while the app is open.</summary>
    public bool UpdateNotice { get; set; } = true;
    public string? LastNote { get; set; }
    /// <summary>The section (tab above the notes list) last shown; null is the first one.</summary>
    public string? Section { get; set; }
    /// <summary>The note last open in each section ("main" is the first one).</summary>
    public Dictionary<string, string> SectionNotes { get; set; } = [];
    /// <summary>Where each note was left on this PC (tab; caret,scroll per tab), the last 300 notes.</summary>
    public Dictionary<string, string> Spots { get; set; } = [];
    public string? LastCategory { get; set; }
    public List<string> Collapsed { get; set; } = ["*trash"];
    public string SyncServer { get; set; } = "https://pxdtek.com";
    /// <summary>The sync key, encrypted for this Windows user (DPAPI). Empty: sync is off.</summary>
    public string SyncKey { get; set; } = "";

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new AppSettings();
        }
        catch
        {
            /* damaged: defaults */
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, AppPaths.SettingsFile, true);
        }
        catch
        {
            /* next change tries again */
        }
    }

    public byte[]? GetSyncKey()
    {
        if (string.IsNullOrEmpty(SyncKey)) return null;
        try
        {
            return ProtectedData.Unprotect(Convert.FromBase64String(SyncKey), Encoding.UTF8.GetBytes("pxdNotepad"), DataProtectionScope.CurrentUser);
        }
        catch
        {
            return null;
        }
    }

    public void SetSyncKey(byte[]? key) =>
        SyncKey = key is null ? "" : Convert.ToBase64String(ProtectedData.Protect(key, Encoding.UTF8.GetBytes("pxdNotepad"), DataProtectionScope.CurrentUser));
}

using System.Runtime.InteropServices;
using System.Text;

namespace pxdVim;

/// <summary>pxd [file]: edit a file in the terminal, the Vim way. pxd --self-test checks the editor.</summary>
public static class Program
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);

    /// <summary>For tests: a crash ends the process without Windows putting up its error box.</summary>
    private static void NoDialogs() => SetErrorMode(0x0001 | 0x0002 | 0x8000);   // FAILCRITICALERRORS | NOGPFAULTERRORBOX | NOOPENFILEERRORBOX

    public static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--self-test")
        {
            NoDialogs();
            return SelfTest.Run();
        }
        if (args.Length >= 1 && args[0] is "--help" or "-h" or "/?")
        {
            Console.WriteLine("pxd [file]   edit a file in the terminal, Vim style (it's made when you first save: :w)");
            foreach (var l in Vim.HelpLines) Console.WriteLine("  " + l);
            return 0;
        }
        if (args.Length >= 1 && args[0] is "--version" or "-v") { Console.WriteLine("pxd " + typeof(Program).Assembly.GetName().Version?.ToString(3)); return 0; }
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("pxd needs a terminal to edit in.");
            return 1;
        }
        var path = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        // "+12" opens at line 12, as in Vim
        var startLine = args.FirstOrDefault(a => a.StartsWith('+') && int.TryParse(a[1..], out _)) is { } plus ? int.Parse(plus[1..]) : 0;
        if (path is not null && path.StartsWith('+')) path = args.Skip(1).FirstOrDefault(a => !a.StartsWith('+'));
        var vim = new Vim();
        Vim.ClipboardGet = Clipboard.Get;
        Vim.ClipboardSet = Clipboard.Set;
        vim.Open(path is null ? null : Path.GetFullPath(path));
        if (startLine > 0) { vim.Row = startLine - 1; vim.Col = vim.FirstNonBlank(Math.Min(vim.Row, vim.Lines.Count - 1)); }
        return new Terminal(vim).Run();
    }
}

/// <summary>Draws the editor in the terminal (its own screen, as Vim has) and reads keys.</summary>
public sealed class Terminal(Vim vim)
{
    private int _w, _h;

    public int Run()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Console.InputEncoding = new UTF8Encoding(false);
        Console.TreatControlCAsInput = true;
        Vt.Enable();
        var o = Console.Out;
        o.Write("\x1b[?1049h\x1b[H");   // a screen of its own; the terminal's comes back on the way out
        try
        {
            Draw();
            while (!vim.Quit)
            {
                // a resized window is drawn again even without a key
                while (!Console.KeyAvailable)
                {
                    Thread.Sleep(15);
                    if (Console.WindowWidth != _w || Console.WindowHeight != _h) Draw();
                }
                do
                {
                    var key = Key(Console.ReadKey(true));
                    if (key is not null) vim.Feed(key);
                }
                while (Console.KeyAvailable && !vim.Quit);   // (a paste comes in as many keys: drawn once at the end)
                if (!vim.Quit) Draw();
            }
        }
        finally
        {
            o.Write("\x1b[0 q\x1b[?25h\x1b[?1049l");
            o.Flush();
        }
        return 0;
    }

    /// <summary>A key as the editor names it: "x", "&lt;Esc&gt;", "&lt;C-r&gt;", "&lt;Up&gt;"…</summary>
    public static string? Key(ConsoleKeyInfo k)
    {
        var ctrl = (k.Modifiers & ConsoleModifiers.Control) != 0;
        switch (k.Key)
        {
            case ConsoleKey.Escape: return "<Esc>";
            case ConsoleKey.Enter: return "<CR>";
            case ConsoleKey.Backspace: return "<BS>";
            case ConsoleKey.Delete: return "<Del>";
            case ConsoleKey.Tab: return (k.Modifiers & ConsoleModifiers.Shift) != 0 ? "<S-Tab>" : "<Tab>";
            case ConsoleKey.UpArrow: return "<Up>";
            case ConsoleKey.DownArrow: return "<Down>";
            case ConsoleKey.LeftArrow: return "<Left>";
            case ConsoleKey.RightArrow: return "<Right>";
            case ConsoleKey.Home: return "<Home>";
            case ConsoleKey.End: return "<End>";
            case ConsoleKey.PageUp: return "<PageUp>";
            case ConsoleKey.PageDown: return "<PageDown>";
            case ConsoleKey.Insert: return "<Insert>";
        }
        if (ctrl && k.Key is >= ConsoleKey.A and <= ConsoleKey.Z) return $"<C-{(char)('a' + (k.Key - ConsoleKey.A))}>";
        if (ctrl && k.KeyChar == '\x1b') return "<Esc>";
        if (k.KeyChar == '\0') return null;
        if (k.KeyChar < ' ') return k.KeyChar switch { '\x1b' => "<Esc>", '\r' => "<CR>", '\t' => "<Tab>", '\b' => "<BS>", _ => $"<C-{(char)(k.KeyChar + 'a' - 1)}>" };
        return k.KeyChar == '<' ? "<" : k.KeyChar.ToString();
    }

    private void Draw()
    {
        _w = Math.Max(10, Console.WindowWidth);
        _h = Math.Max(3, Console.WindowHeight);
        vim.Width = _w;
        vim.Height = _h - 2;
        vim.Clamp();
        var frame = Screen.Render(vim, _w, _h, color: true);
        Console.Out.Write(frame);
        Console.Out.Flush();
    }
}

/// <summary>The screen as text with terminal colour codes (or plain, for the self-test).</summary>
public static class Screen
{
    public static string Render(Vim v, int w, int h, bool color)
    {
        var sb = new StringBuilder(w * h * 2);
        string Esc(string s) => color ? "\x1b[" + s : "";
        sb.Append(Esc("?25l")).Append(Esc("H"));
        var gutter = v.Gutter();
        var room = Math.Max(1, w - gutter);
        var ((sr, sc), (er, ec)) = v.Ordered();
        var visual = v.Mode is Mode.Visual or Mode.VisualLine;
        for (var y = 0; y < h - 2; y++)
        {
            var row = v.Top + y;
            if (color) sb.Append(Esc("2K"));
            if (row >= v.Lines.Count)
            {
                sb.Append(Esc("34m")).Append('~').Append(Esc("0m"));
                sb.Append(color ? "\r\n" : "\n");
                continue;
            }
            if (gutter > 0)
            {
                var num = v.RelativeNumber && row != v.Row ? Math.Abs(row - v.Row) : row + 1;
                sb.Append(Esc(row == v.Row ? "33m" : "90m")).Append(num.ToString().PadLeft(gutter - 1)).Append(' ').Append(Esc("0m"));
            }
            // the visible part of the line, with tabs opened out
            var line = v.Lines[row];
            var hits = color ? v.Matches(row).ToList() : [];
            var x = 0;
            var on = "";
            for (var i = 0; i <= line.Length && x < v.Left + room; i++)
            {
                if (i == line.Length) break;
                var ch = line[i];
                var cells = ch == '\t' ? v.TabStop - x % v.TabStop : 1;
                var inVisual = visual && (v.Mode == Mode.VisualLine ? row >= sr && row <= er : (row, i).CompareTo((sr, sc)) >= 0 && (row, i).CompareTo((er, ec)) <= 0);
                var inHit = hits.Any(hh => i >= hh.From && i < hh.From + hh.Length);
                var want = inVisual ? "7m" : inHit ? "30;43m" : "";
                for (var cell = 0; cell < cells; cell++, x++)
                {
                    if (x < v.Left || x >= v.Left + room) continue;
                    if (want != on) { sb.Append(Esc("0m")); if (want.Length > 0) sb.Append(Esc(want)); on = want; }
                    sb.Append(ch == '\t' ? ' ' : char.IsControl(ch) ? '?' : ch);
                }
            }
            if (on.Length > 0) sb.Append(Esc("0m"));
            if (visual && v.Mode == Mode.VisualLine && row >= sr && row <= er && line.Length == 0) sb.Append(Esc("7m")).Append(' ').Append(Esc("0m"));
            sb.Append(color ? "\r\n" : "\n");
        }

        // status line: mode, file, changed, position
        var mode = v.Mode switch { Mode.Insert => "INSERT", Mode.Replace => "REPLACE", Mode.Visual => "VISUAL", Mode.VisualLine => "V-LINE", Mode.Command => "COMMAND", _ => "NORMAL" };
        var name = v.Path is null ? "[No Name]" : Path.GetFileName(v.Path);
        var left = $" {mode}  {name}{(v.Dirty ? " [+]" : "")}";
        var pos = v.Lines.Count <= v.Height ? "All" : v.Top == 0 ? "Top" : v.Top + v.Height >= v.Lines.Count ? "Bot" : $"{v.Top * 100 / Math.Max(1, v.Lines.Count - v.Height)}%";
        var right = $"{v.Pending}   {v.Row + 1},{v.Col + 1}   {pos} ";
        var status = left + new string(' ', Math.Max(1, w - left.Length - right.Length)) + right;
        if (status.Length > w) status = status[..w];
        var modeColour = v.Mode switch { Mode.Insert or Mode.Replace => "30;42m", Mode.Visual or Mode.VisualLine => "30;45m", _ => "30;46m" };
        if (color) sb.Append(Esc("2K")).Append(Esc(modeColour)).Append(status[..Math.Min(status.Length, mode.Length + 2)]).Append(Esc("0m")).Append(Esc("7m")).Append(status[Math.Min(status.Length, mode.Length + 2)..]).Append(Esc("0m")).Append("\r\n");
        else sb.Append(status).Append('\n');

        // the bottom line: what's being typed after : / ?, or the last message
        var bottom = v.Mode == Mode.Command ? v.CommandKind + v.CommandLine : v.Message;
        if (bottom.Length > w - 1) bottom = v.Mode == Mode.Command ? bottom[^(w - 1)..] : bottom[..(w - 1)];
        if (color) sb.Append(Esc("2K")).Append(v.MessageIsError && v.Mode != Mode.Command ? Esc("31m") : "").Append(bottom).Append(Esc("0m"));
        else sb.Append(bottom);

        if (!color) return sb.ToString();
        // the cursor: a block, a bar while typing, on the bottom line for ":"
        if (v.Mode == Mode.Command) sb.Append(Esc($"{h};{Math.Min(w, bottom.Length + 1)}H"));
        else
        {
            var cx = gutter + v.ScreenCol(v.Row, v.Col) - v.Left;
            if (v.Mode is Mode.Normal or Mode.Visual or Mode.VisualLine && v.Col < v.Lines[v.Row].Length && v.Lines[v.Row][v.Col] == '\t')
                cx = gutter + v.ScreenCol(v.Row, v.Col + 1) - 1 - v.Left;   // (on a tab, Vim's block sits at its end)
            sb.Append(Esc($"{v.Row - v.Top + 1};{Math.Clamp(cx + 1, 1, w)}H"));
        }
        sb.Append(Esc(v.Mode is Mode.Insert or Mode.Command ? "6 q" : v.Mode == Mode.Replace ? "4 q" : "2 q")).Append(Esc("?25h"));
        return sb.ToString();
    }
}

/// <summary>Turns on the terminal's own colour and cursor codes (Windows consoles need asking).</summary>
internal static partial class Vt
{
    [LibraryImport("kernel32.dll")] private static partial IntPtr GetStdHandle(int n);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetConsoleMode(IntPtr h, out uint mode);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetConsoleMode(IntPtr h, uint mode);

    public static void Enable()
    {
        var h = GetStdHandle(-11);
        if (GetConsoleMode(h, out var m)) SetConsoleMode(h, m | 0x0004 /* VIRTUAL_TERMINAL_PROCESSING */ | 0x0008 /* DISABLE_NEWLINE_AUTO_RETURN */);
    }
}

/// <summary>The Windows clipboard, for "+y and "+p.</summary>
internal static partial class Clipboard
{
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenClipboard(IntPtr owner);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseClipboard();
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool EmptyClipboard();
    [LibraryImport("user32.dll")] private static partial IntPtr GetClipboardData(uint format);
    [LibraryImport("user32.dll")] private static partial IntPtr SetClipboardData(uint format, IntPtr mem);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GlobalLock(IntPtr mem);
    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalUnlock(IntPtr mem);
    private const uint Unicode = 13;

    private static bool Open()
    {
        for (var i = 0; i < 10; i++) { if (OpenClipboard(IntPtr.Zero)) return true; Thread.Sleep(20); }
        return false;
    }

    public static string? Get()
    {
        if (!Open()) return null;
        try
        {
            var h = GetClipboardData(Unicode);
            if (h == IntPtr.Zero) return null;
            var p = GlobalLock(h);
            try { return Marshal.PtrToStringUni(p); }
            finally { GlobalUnlock(h); }
        }
        finally { CloseClipboard(); }
    }

    public static void Set(string text)
    {
        if (!Open()) return;
        try
        {
            EmptyClipboard();
            var bytes = (text.Length + 1) * 2;
            var mem = GlobalAlloc(0x0002 /* MOVEABLE */, (nuint)bytes);
            var p = GlobalLock(mem);
            Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
            Marshal.WriteInt16(p, text.Length * 2, 0);
            GlobalUnlock(mem);
            SetClipboardData(Unicode, mem);
        }
        finally { CloseClipboard(); }
    }
}

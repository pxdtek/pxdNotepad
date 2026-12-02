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
            Console.WriteLine("pxd .        list a folder (Enter opens, - goes up)     pxd --clean   without ~/.pxdrc and the extras");
            foreach (var l in Vim.HelpLines) Console.WriteLine("  " + l);
            return 0;
        }
        // pxd --frame file [width height]: one screen of the file, in colour, to stdout (for checking how it looks)
        if (args.Length >= 2 && args[0] == "--frame")
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            var fv = new Vim { Width = args.Length > 2 ? int.Parse(args[2]) : 100, Height = (args.Length > 3 ? int.Parse(args[3]) : 30) - 2 };
            fv.Open(Path.GetFullPath(args[1]));
            fv.Modern();
            fv.Branch = Git.Branch(fv.Path!);
            if (fv.Branch is not null && Git.Committed(fv.Path!) is { } committed) fv.Signs = Git.Signs(committed, fv.Lines);
            foreach (var k in args.Skip(4)) fv.FeedAll(k);
            Console.Out.Write(Screen.Render(fv, fv.Width, fv.Height + 2, color: true));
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
        var clean = args.Contains("--clean");
        var vim = new Vim { Height = Math.Max(1, Console.WindowHeight - 2), Width = Math.Max(10, Console.WindowWidth) };
        Vim.ClipboardGet = Clipboard.Get;
        Vim.ClipboardSet = Clipboard.Set;
        vim.Open(path is null ? null : Path.GetFullPath(path));
        if (!clean)
        {
            vim.Modern();
            var message = (vim.Message, vim.MessageIsError);
            vim.RunRc();
            if (!vim.MessageIsError) (vim.Message, vim.MessageIsError) = message;
        }
        if (startLine > 0) { vim.Row = startLine - 1; vim.Col = vim.FirstNonBlank(Math.Min(vim.Row, vim.Lines.Count - 1)); }
        else if (!clean) vim.RestorePlace();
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
                // a resized window, the end of the yank flash, or git's answer: drawn again even without a key
                while (!Console.KeyAvailable)
                {
                    Thread.Sleep(15);
                    var flashOver = _flashing && Environment.TickCount64 >= vim.FlashUntil;
                    if (Console.WindowWidth != _w || Console.WindowHeight != _h || flashOver || _committedNew) Draw();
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
            o.Write("\x1b[0m\x1b[0 q\x1b[?25h\x1b[?1049l");
            o.Flush();
            vim.SavePlace();
        }
        return 0;
    }

    // git: the file as committed (asked for in the background), and the lines as they were when the marks were made
    private volatile string[]? _committed;
    private volatile bool _committedNew;
    private string? _gitFor;
    private string?[] _signedLines = [];
    private bool _flashing;

    private void Signs()
    {
        if (vim.Path != _gitFor)
        {
            _gitFor = vim.Path;
            _committed = null;
            vim.Signs = null;
            _signedLines = [];
            var path = vim.Path;
            if (path is not null && !vim.IsFolder && vim.Branch is not null)
                Task.Run(() =>
                {
                    var lines = Git.Committed(path);
                    if (path != _gitFor) return;
                    _committed = lines;
                    _committedNew = true;
                });
        }
        if (_committed is not { } old) return;
        // only worked out again when a line has changed (lines are new strings when edited)
        var same = !_committedNew && _signedLines.Length == vim.Lines.Count;
        for (var i = 0; same && i < _signedLines.Length; i++) same = ReferenceEquals(_signedLines[i], vim.Lines[i]);
        if (same && vim.Signs is not null) return;
        _committedNew = false;
        vim.Signs = Git.Signs(old, vim.Lines);
        _signedLines = [.. vim.Lines];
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
        try { Signs(); } catch { vim.Signs = null; }
        vim.Clamp();
        _flashing = Environment.TickCount64 < vim.FlashUntil;
        var frame = Screen.Render(vim, _w, _h, color: true);
        Console.Out.Write(frame);
        Console.Out.Flush();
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

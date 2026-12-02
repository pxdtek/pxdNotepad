using System.Runtime.CompilerServices;
using System.Text;

namespace pxdVim;

/// <summary>
/// The screen as text with terminal colour codes (or plain, for the self-test): line numbers, the cursor line,
/// syntax colours, indent guides, matching brackets, search hits, git marks and a lualine-style status line.
/// Colours are 24-bit, in the Tokyo Night way.
/// </summary>
public static class Screen
{
    private static string Fg(int rgb) => $"38;2;{rgb >> 16};{(rgb >> 8) & 255};{rgb & 255}";
    private static string Bg(int rgb) => $"48;2;{rgb >> 16};{(rgb >> 8) & 255};{rgb & 255}";

    private static readonly string[] TokStyle = BuildTokStyles();
    private static string[] BuildTokStyles()
    {
        var s = new string[Enum.GetValues<Tok>().Length];
        s[(int)Tok.Text] = "";
        s[(int)Tok.Comment] = "3;" + Fg(0x6a729a);
        s[(int)Tok.String] = Fg(0x9ece6a);
        s[(int)Tok.Number] = Fg(0xff9e64);
        s[(int)Tok.Keyword] = Fg(0xbb9af7);
        s[(int)Tok.Type] = Fg(0x2ac3de);
        s[(int)Tok.Function] = Fg(0x7aa2f7);
        s[(int)Tok.Constant] = Fg(0xff9e64);
        s[(int)Tok.Operator] = Fg(0x89ddff);
        s[(int)Tok.Tag] = Fg(0xf7768e);
        s[(int)Tok.Attr] = Fg(0x7dcfff);
        s[(int)Tok.Heading] = "1;" + Fg(0x7aa2f7);
        s[(int)Tok.Preproc] = Fg(0x7dcfff);
        s[(int)Tok.Variable] = Fg(0xe0af68);
        s[(int)Tok.Added] = Fg(0x9ece6a);
        s[(int)Tok.Removed] = Fg(0xf7768e);
        s[(int)Tok.Folder] = "1;" + Fg(0x7aa2f7);
        return s;
    }

    private static readonly string CursorLineBg = Bg(0x292e42), VisualBg = Bg(0x364a82), SearchStyle = Bg(0x3d59a1) + ";" + Fg(0xc0caf5),
        CurSearchStyle = Bg(0xff9e64) + ";" + Fg(0x1a1b26), MatchStyle = "1;" + Fg(0xff9e64) + ";" + Bg(0x3b4261), TrailBg = Bg(0x7a2e3a),
        FlashStyle = Bg(0xe0af68) + ";" + Fg(0x1a1b26), CcBg = Bg(0x1f2335), GuideFg = Fg(0x3b4261), LineNr = Fg(0x545c7e),
        CurLineNr = "1;" + Fg(0xff9e64), Tilde = Fg(0x3b4261), Dark = Fg(0x1a1b26),
        BarBg = Bg(0x1f2335), BarFg = Fg(0xa9b1d6), Bar2Bg = Bg(0x3b4261), Bar2Fg = Fg(0xc0caf5),
        SignAdd = Fg(0x449dab), SignChange = Fg(0x6183bb), SignDel = Fg(0x914c54);

    private static int ModeColour(Mode m) => m switch
    {
        Mode.Insert => 0x9ece6a,
        Mode.Replace => 0xf7768e,
        Mode.Visual or Mode.VisualLine => 0xbb9af7,
        Mode.Command => 0xe0af68,
        _ => 0x7aa2f7,
    };

    // where each line's colouring starts (a comment or string left open above), kept between frames
    private sealed class Cache
    {
        public Lang? Lang;
        public readonly List<(string? Line, int In, int Out)> Rows = [];
    }
    private static readonly ConditionalWeakTable<Vim, Cache> Caches = [];

    private static int StateAt(Vim v, int row)
    {
        var cache = Caches.GetOrCreateValue(v);
        if (cache.Lang != v.Lang) { cache.Rows.Clear(); cache.Lang = v.Lang; }
        var from = Math.Max(0, row - 20000);   // (very long files: start fresh a long way up)
        var state = 0;
        for (var r = from; r < row; r++)
        {
            var line = v.Lines[r];
            while (cache.Rows.Count <= r) cache.Rows.Add((null, 0, 0));
            var c = cache.Rows[r];
            if (ReferenceEquals(c.Line, line) && c.In == state) { state = c.Out; continue; }
            var s = state;
            Syntax.Line(v.Lang, line, ref s);
            cache.Rows[r] = (line, state, s);
            state = s;
        }
        if (cache.Rows.Count > v.Lines.Count + 100) cache.Rows.RemoveRange(v.Lines.Count, cache.Rows.Count - v.Lines.Count);
        return state;
    }

    private static int Width(string line, int tabStop, int upTo)
    {
        var x = 0;
        for (var i = 0; i < upTo && i < line.Length; i++) x = line[i] == '\t' ? (x / tabStop + 1) * tabStop : x + 1;
        return x;
    }

    /// <summary>How far in the indent guides go on a line (a blank line takes the lesser of the lines around it).</summary>
    private static int GuideDepth(Vim v, int row)
    {
        var line = v.Lines[row];
        if (line.Trim().Length > 0) return Width(line, v.TabStop, line.Length - line.TrimStart(' ', '\t').Length);
        int up = -1, down = -1;
        for (var r = row - 1; r >= 0 && r >= row - 200; r--) if (v.Lines[r].Trim().Length > 0) { up = GuideDepth(v, r); break; }
        for (var r = row + 1; r < v.Lines.Count && r <= row + 200; r++) if (v.Lines[r].Trim().Length > 0) { down = GuideDepth(v, r); break; }
        return up < 0 || down < 0 ? 0 : Math.Min(up, down);
    }

    public static string Render(Vim v, int w, int h, bool color)
    {
        var sb = new StringBuilder(w * h * 4);
        string Esc(string s) => color ? "\x1b[" + s : "";
        sb.Append(Esc("?25l")).Append(Esc("H"));
        var gutter = v.Gutter();
        var numW = v.NumberWidth();
        var room = Math.Max(1, w - gutter);
        var ((sr, sc), (er, ec)) = v.Ordered();
        var visual = v.Mode is Mode.Visual or Mode.VisualLine;
        var syntax = color && v.Syntax_;
        var state = syntax ? StateAt(v, Math.Min(v.Top, v.Lines.Count)) : 0;
        var pair = color ? v.BracketPair() : null;
        var flash = color && Environment.TickCount64 < v.FlashUntil ? v.Flash : default((int, int, int, int, bool)?);
        var sw = Math.Max(1, v.ShiftWidth == 0 ? v.TabStop : v.ShiftWidth);

        for (var y = 0; y < h - 2; y++)
        {
            var row = v.Top + y;
            if (color) sb.Append(Esc("0m")).Append(Esc("2K"));
            if (row >= v.Lines.Count)
            {
                sb.Append(Esc(Tilde + "m")).Append('~').Append(Esc("0m"));
                sb.Append(color ? "\r\n" : "\n");
                continue;
            }
            var cl = color && v.CursorLine && row == v.Row && !visual;
            var line = v.Lines[row];

            // the sign column (git) and the line numbers
            if (v.Signs is not null)
            {
                if (color && v.Signs.TryGetValue(row, out var sign))
                    sb.Append(Esc(sign switch { '+' => SignAdd, '~' => SignChange, _ => SignDel } + "m")).Append(sign switch { '+' or '~' => '▎', '_' => '▁', _ => '▔' }).Append(Esc("0m")).Append(' ');
                else sb.Append("  ");
            }
            if (numW > 0)
            {
                var num = v.RelativeNumber && row != v.Row ? Math.Abs(row - v.Row) : row + 1;
                var text = v.RelativeNumber && v.Number && row == v.Row ? (row + 1).ToString().PadRight(numW - 1) : num.ToString().PadLeft(numW - 1);
                if (color) sb.Append(Esc((row == v.Row ? CurLineNr : LineNr) + (cl ? ";" + CursorLineBg : "") + "m")).Append(text).Append(' ').Append(Esc("0m"));
                else sb.Append(text).Append(' ');
            }

            var toks = syntax ? Syntax.Line(v.Lang, line, ref state) : null;
            var hits = color ? v.Matches(row).ToList() : [];
            var lead = line.Length - line.TrimStart(' ', '\t').Length;
            var trailFrom = color && v.ShowTrailing && !v.IsFolder && !(row == v.Row && v.Mode is Mode.Insert or Mode.Replace) ? line.TrimEnd(' ', '\t').Length : int.MaxValue;
            var guides = color && v.IndentGuides && !v.IsFolder ? GuideDepth(v, row) : 0;
            var x = 0;
            var on = "";
            void Put(char glyph, string style)
            {
                if (x >= v.Left && x < v.Left + room)
                {
                    if (style != on) { sb.Append(Esc("0m")); if (style.Length > 0) sb.Append(Esc(style + "m")); on = style; }
                    sb.Append(glyph);
                }
                x++;
            }
            for (var i = 0; i < line.Length && x < v.Left + room; i++)
            {
                var ch = line[i];
                var cells = ch == '\t' ? v.TabStop - x % v.TabStop : 1;
                var inVisual = visual && (v.Mode == Mode.VisualLine ? row >= sr && row <= er : (row, i).CompareTo((sr, sc)) >= 0 && (row, i).CompareTo((er, ec)) <= 0);
                string style;
                if (!color) style = "";
                else
                {
                    var fg = toks is null ? "" : TokStyle[(int)toks[i]];
                    string? bg = null;
                    var hit = hits.FindIndex(hh => i >= hh.From && i < hh.From + hh.Length);
                    if (inVisual) bg = VisualBg;
                    else if (flash is { } f && (f.Item5 ? row >= f.Item1 && row <= f.Item3 : (row, i).CompareTo((f.Item1, f.Item2)) >= 0 && (row, i).CompareTo((f.Item3, f.Item4)) <= 0)) { bg = FlashStyle; fg = ""; }
                    else if (hit >= 0) { var cur = row == v.Row && v.Col >= hits[hit].From && v.Col < hits[hit].From + hits[hit].Length; bg = cur ? CurSearchStyle : SearchStyle; fg = ""; }
                    else if (pair is { } p && (p.A == (row, i) || p.B == (row, i))) { bg = MatchStyle; fg = ""; }
                    else if (i >= trailFrom) bg = TrailBg;
                    else if (cl) bg = CursorLineBg;
                    else if (v.ColorColumn > 0 && x == v.ColorColumn - 1) bg = CcBg;
                    style = bg is null ? fg : fg.Length == 0 ? bg : fg + ";" + bg;
                }
                for (var cell = 0; cell < cells; cell++)
                {
                    var isGuide = color && i < lead && x < guides && x % sw == 0 && !inVisual && i < trailFrom;
                    if (isGuide) Put('│', GuideFg + (cl ? ";" + CursorLineBg : ""));
                    else Put(ch == '\t' ? ' ' : char.IsControl(ch) ? '?' : ch, style);
                }
            }
            if (!color)
            {
                if (visual && v.Mode == Mode.VisualLine && row >= sr && row <= er && line.Length == 0) sb.Append(' ');
                sb.Append('\n');
                continue;
            }
            // past the end of the text: guides on blank lines, a selected empty line, the colour column, the cursor line
            if (line.Length == 0)
            {
                if (visual && v.Mode == Mode.VisualLine && row >= sr && row <= er) Put(' ', VisualBg);
                else while (x < guides && x < v.Left + room) Put(x % sw == 0 ? '│' : ' ', x % sw == 0 ? GuideFg + (cl ? ";" + CursorLineBg : "") : cl ? CursorLineBg : "");
            }
            if (v.ColorColumn > 0 && x < v.ColorColumn && v.ColorColumn - 1 < v.Left + room)
            {
                while (x < v.ColorColumn - 1) Put(' ', cl ? CursorLineBg : "");
                Put(' ', cl ? CursorLineBg : CcBg);
            }
            var used = Math.Max(0, Math.Min(x, v.Left + room) - v.Left);
            if (used < room)
            {
                sb.Append(Esc("0m"));
                if (cl) sb.Append(Esc(CursorLineBg + "m")).Append(Esc("K"));
            }
            sb.Append(Esc("0m")).Append("\r\n");
        }

        StatusLine(v, w, color, sb, Esc);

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

    /// <summary>
    /// Mode, branch, file on the left; keys being typed, search count, file type, encoding, line ends, how far
    /// down and line:column on the right (as lualine has it).
    /// </summary>
    private static void StatusLine(Vim v, int w, bool color, StringBuilder sb, Func<string, string> esc)
    {
        var mode = v.Mode switch { Mode.Insert => "INSERT", Mode.Replace => "REPLACE", Mode.Visual => "VISUAL", Mode.VisualLine => "V-LINE", Mode.Command => "COMMAND", _ => "NORMAL" };
        var name = v.Path is null ? "[No Name]" : v.IsFolder ? v.Path : System.IO.Path.GetFileName(v.Path);
        var pos = v.Lines.Count <= v.Height ? "All" : v.Top == 0 ? "Top" : v.Top + v.Height >= v.Lines.Count ? "Bot" : $"{v.Top * 100 / Math.Max(1, v.Lines.Count - v.Height)}%";
        var count = v.SearchCount();
        var mc = ModeColour(v.Mode);
        var modeStyle = "1;" + Dark + ";" + Bg(mc);
        // sections: text and style, left then right
        var left = new List<(string Text, string Style)> { ($" {mode} ", modeStyle) };
        if (v.Branch is { } br) left.Add(($" {br} ", Bar2Fg + ";" + Bar2Bg));
        left.Add(($" {name}{(v.Dirty ? " [+]" : "")} ", BarFg + ";" + BarBg));
        var right = new List<(string Text, string Style)>();
        var info = new List<string>();
        if (v.Pending.Length > 0) info.Add(v.Pending);
        if (count is { } c) info.Add($"[{c.At}/{c.Of}]");
        if (!v.IsFolder)
        {
            if (v.FileType.Length > 0) info.Add(v.FileType);
            info.Add(v.Encoding_);
            info.Add(v.Format);
        }
        if (info.Count > 0) right.Add((" " + string.Join("  ", info) + " ", BarFg + ";" + BarBg));
        right.Add(($" {pos} ", Bar2Fg + ";" + Bar2Bg));
        right.Add(($" {v.Row + 1}:{v.Col + 1} ", modeStyle));

        int Len(List<(string Text, string Style)> l) => l.Sum(s => s.Text.Length);
        // too narrow: the extras go first, then the file name is shortened
        while (Len(left) + Len(right) > w && right.Count > 2) right.RemoveAt(0);
        while (Len(left) + Len(right) > w && left.Count > 2) left.RemoveAt(1);
        if (Len(left) + Len(right) > w)
        {
            var last = left[^1];
            var keep = Math.Max(0, last.Text.Length - (Len(left) + Len(right) - w));
            left[^1] = (last.Text[..keep], last.Style);
        }
        if (Len(left) + Len(right) > w) right.Clear();
        var gap = Math.Max(0, w - Len(left) - Len(right));
        if (color) sb.Append(esc("2K"));
        foreach (var (text, style) in left) sb.Append(esc(style + "m")).Append(text);
        sb.Append(esc("0;" + BarBg + "m")).Append(new string(' ', gap));
        foreach (var (text, style) in right) sb.Append(esc("0m")).Append(esc(style + "m")).Append(text);
        sb.Append(esc("0m")).Append(color ? "\r\n" : "\n");
    }
}

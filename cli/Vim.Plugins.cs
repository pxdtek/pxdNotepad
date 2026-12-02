using System.Text;

namespace pxdVim;

/// <summary>
/// What most Neovim set-ups add on top of plain Vim, built in: cursor line, syntax colours, indent guides, bracket
/// pairs (nvim-autopairs), gc to comment (vim-commentary), ys/cs/ds (vim-surround), indent detection (vim-sleuth),
/// the last cursor spot (lastplace), a flash on yank, a folder listing (netrw), and ~/.pxdrc.
/// Off in a bare <see cref="Vim"/> (the self-test's plain Vim); <see cref="Modern"/> turns them on.
/// </summary>
public sealed partial class Vim
{
    public bool CursorLine, Syntax_, AutoPairs, IndentGuides, HighlightYank, MatchParen, ShowTrailing, Sleuth_, Surround_;
    public int ScrollOff, ColorColumn;
    public Lang Lang = Syntax.For(null);
    public bool IsFolder;

    /// <summary>Git marks per line (null outside a repository), and the branch.</summary>
    public Dictionary<int, char>? Signs;
    public string? Branch;

    /// <summary>The yank flash: what was yanked, until when.</summary>
    public (int R1, int C1, int R2, int C2, bool Lines) Flash;
    public long FlashUntil;

    /// <summary>The usual Neovim set-up.</summary>
    public void Modern()
    {
        Number = true;
        CursorLine = true;
        Syntax_ = true;
        AutoPairs = true;
        IndentGuides = true;
        HighlightYank = true;
        MatchParen = true;
        ShowTrailing = true;
        Sleuth_ = true;
        Surround_ = true;
        IgnoreCase = true;
        SmartCase = true;
        ScrollOff = 5;
        if (!IsFolder) Sleuth();
    }

    private void FileOpened()
    {
        Lang = IsFolder ? Syntax.Folder : Syntax.For(Path);
        Branch = Path is null ? null : Git.Branch(Path);
        Signs = null;
        if (Sleuth_ && !IsFolder) Sleuth();
    }

    // ── vim-sleuth: tabs or spaces, and how many, from the file itself ──

    public void Sleuth()
    {
        int tabs = 0, spaces = 0, prev = 0;
        var steps = new Dictionary<int, int>();
        foreach (var line in Lines.Take(5000))
        {
            if (line.Trim().Length == 0) continue;
            if (line[0] == '\t') { tabs++; prev = 0; continue; }
            var ind = 0;
            while (ind < line.Length && line[ind] == ' ') ind++;
            if (ind > 0 && line.TrimStart().StartsWith('*')) continue;   // (the * of a /** */ comment)
            if (ind > 0) spaces++;
            var step = Math.Abs(ind - prev);
            if (step is >= 2 and <= 8) steps[step] = steps.GetValueOrDefault(step) + 1;
            prev = ind;
        }
        if (tabs > spaces) { ExpandTab = false; TabStop = ShiftWidth = 4; return; }
        if (spaces > 0 && steps.Count > 0)
        {
            ExpandTab = true;
            var best = steps.OrderByDescending(p => p.Value).ThenBy(p => p.Key).First().Key;
            // 2 and 4 both seen: 2 when it's a real share, else 4 (deeper steps are often 2 levels at once)
            ShiftWidth = best;
            TabStop = Math.Max(best, 4);
            return;
        }
        // nothing to go by: the language's usual way
        ExpandTab = Lang.Name is not ("go" or "bat");
        ShiftWidth = Lang.Name is "yaml" or "json" or "xml" or "ruby" or "lua" or "markdown" ? 2 : 4;
        TabStop = 4;
    }

    // ── vim-commentary: gc{motion}, gcc, {Visual}gc ──

    private void ToggleComment(int r1, int r2)
    {
        var form = Lang.CommentString;
        var cut = form.IndexOf("%s", StringComparison.Ordinal);
        var left = form[..cut].TrimEnd();
        var right = form[(cut + 2)..].TrimStart();
        var rows = Enumerable.Range(r1, r2 - r1 + 1).Where(r => Lines[r].Trim().Length > 0).ToList();
        if (rows.Count == 0) return;
        bool Commented(string l)
        {
            var t = l.Trim();
            return t.StartsWith(left, StringComparison.OrdinalIgnoreCase) && (right.Length == 0 || t.EndsWith(right, StringComparison.Ordinal) && t.Length >= left.Length + right.Length);
        }
        if (rows.All(r => Commented(Lines[r])))
        {
            foreach (var r in rows)
            {
                var l = Lines[r];
                var at = Indent(l).Length;
                var body = l[(at + left.Length)..];
                if (body.StartsWith(' ')) body = body[1..];
                if (right.Length > 0)
                {
                    body = body.TrimEnd();
                    body = body[..^right.Length];
                    if (body.EndsWith(' ')) body = body[..^1];
                }
                Lines[r] = l[..at] + body;
            }
        }
        else
        {
            var col = rows.Min(r => Indent(Lines[r]).Length);
            foreach (var r in rows)
            {
                var l = Lines[r];
                Lines[r] = l[..col] + left + " " + l[col..] + (right.Length > 0 ? " " + right : "");
            }
        }
        Row = r1;
        Col = FirstNonBlank(r1);
    }

    // ── vim-surround: ys{motion}{char}, yss{char}, ds{char}, cs{old}{new}, {Visual}S{char} ──

    private static (string Open, string Close)? SurroundPair(string key)
    {
        if (KeyChar(key) is not { } ch || ch == '\n') return null;
        return ch switch
        {
            '(' => ("( ", " )"),
            ')' or 'b' => ("(", ")"),
            '[' => ("[ ", " ]"),
            ']' or 'r' => ("[", "]"),
            '{' => ("{ ", " }"),
            '}' or 'B' => ("{", "}"),
            '<' => ("< ", " >"),
            '>' or 'a' => ("<", ">"),
            _ => (ch.ToString(), ch.ToString()),
        };
    }

    /// <summary>Puts a pair around a piece of text (on one line or over several).</summary>
    private void AddSurround(int r1, int c1, int r2, int c2, bool lines, (string Open, string Close) pair)
    {
        if (lines)
        {
            c1 = Indent(Lines[r1]).Length;
            c2 = Lines[r2].TrimEnd().Length - 1;
        }
        if (r2 == r1 && c2 < c1) return;
        Lines[r2] = Lines[r2][..(c2 + 1)] + pair.Close + Lines[r2][(c2 + 1)..];
        Lines[r1] = Lines[r1][..c1] + pair.Open + Lines[r1][c1..];
        (Row, Col) = (r1, c1);
    }

    /// <summary>Where the pair around the cursor is: its opening and closing character.</summary>
    private ((int Row, int Col) Open, (int Row, int Col) Close)? FindSurround(string key)
    {
        if (KeyChar(key) is not { } ch) return null;
        var what = ch switch { 'b' => "(", 'B' => "{", 'r' => "[", 'a' => "<", _ => ch.ToString() };
        if (what is "\"" or "'" or "`")
        {
            var m = TextObject(false, what, 1);
            if (m.Need != Need.Done) return null;
            // inside "…": the quotes are just outside it (an empty one is given as from > to)
            var open = (m.FromRow, m.FromCol - 1);
            var close = m.Inclusive ? (m.Row, m.Col + 1) : (m.Row, m.FromCol);
            return (open, close);
        }
        if (what is "(" or ")" or "[" or "]" or "{" or "}" or "<" or ">")
        {
            var m = TextObject(true, what, 1);
            if (m.Need != Need.Done) return null;
            return ((m.FromRow, m.FromCol), (m.Row, m.Col));
        }
        // any other character: the nearest one each side on this line
        var line = Lines[Row];
        var a = line.LastIndexOf(ch, Math.Max(0, Col - (Col < line.Length && line[Col] == ch ? 1 : 0)));
        if (Col < line.Length && line[Col] == ch && a < 0) a = Col;
        if (a < 0) return null;
        var b = line.IndexOf(ch, Math.Max(a + 1, Col == a ? a + 1 : Col));
        if (b < 0) return null;
        return ((Row, a), (Row, b));
    }

    private bool ChangeSurround(string oldKey, (string Open, string Close)? to)
    {
        if (FindSurround(oldKey) is not { } at) return false;
        var trim = KeyChar(oldKey) is '(' or '[' or '{' or '<';
        var ((or, oc), (cr, cc)) = at;
        var close = Lines[cr];
        var closeFrom = cc;
        if (trim) while (closeFrom > 0 && close[closeFrom - 1] == ' ' && (cr != or || closeFrom - 1 > oc)) closeFrom--;
        Lines[cr] = close[..closeFrom] + (to?.Close ?? "") + close[(cc + 1)..];
        var open = Lines[or];
        var openTo = oc + 1;
        if (trim) while (openTo < open.Length && open[openTo] == ' ' && (cr != or || openTo < closeFrom)) openTo++;
        Lines[or] = open[..oc] + (to?.Open ?? "") + open[openTo..];
        (Row, Col) = (or, oc);
        return true;
    }

    private Need Surround(string op, List<string> k, int j, int count)
    {
        switch (op)
        {
            case "d":
                {
                    if (k.Count <= j + 1) return Need.More;
                    Remember(); StartRecording(k);
                    if (ChangeSurround(k[j + 1], null)) Done(); else { _inChange = false; }
                    return Need.Done;
                }
            case "c":
                {
                    if (k.Count <= j + 2) return Need.More;
                    if (SurroundPair(k[j + 2]) is not { } to) return Need.Bad;
                    Remember(); StartRecording(k);
                    if (ChangeSurround(k[j + 1], to)) Done(); else { _inChange = false; }
                    return Need.Done;
                }
            default:   // ys
                {
                    var at = j + 1;
                    if (k.Count <= at) return Need.More;
                    int r1, c1, r2, c2;
                    bool lines;
                    if (k[at] == "s")
                    {
                        (r1, c1, r2, lines) = (Row, 0, Math.Min(Lines.Count - 1, Row + count - 1), true);
                        c2 = Lines[r2].Length;
                    }
                    else
                    {
                        var m = Motion(k, ref at, count, "y");
                        if (m.Need != Need.Done) return m.Need;
                        (r1, c1, r2, c2) = (Row, Col, m.Row, m.Col);
                        if (m.TextObject) (r1, c1) = (m.FromRow, m.FromCol);
                        if ((r2, c2).CompareTo((r1, c1)) < 0) (r1, c1, r2, c2) = (r2, c2, r1, c1);
                        lines = m.Lines;
                        if (!m.Lines && !m.Inclusive) { if (c2 == 0 && r2 > r1) { r2--; c2 = Lines[r2].Length - 1; } else c2--; }
                        // ysiw) on "word " stops before the space
                        while (!lines && r2 == r1 && c2 > c1 && c2 < Lines[r2].Length && Lines[r2][c2] == ' ') c2--;
                    }
                    if (k.Count <= at + 1) return Need.More;
                    if (SurroundPair(k[at + 1]) is not { } pair) return Need.Bad;
                    Remember(); StartRecording(k);
                    AddSurround(r1, c1, r2, Math.Min(c2, Math.Max(0, Lines[r2].Length - 1)), lines, pair);
                    Done();
                    return Need.Done;
                }
        }
    }

    // ── nvim-autopairs ──

    private const string Openers = "([{", Closers = ")]}";

    /// <summary>Typing with pairs: ( gives (), ) over a ) just moves on, a quote pairs where it can. True when it's dealt with.</summary>
    private bool PairKey(string key)
    {
        if (!AutoPairs || Mode != Mode.Insert || IsFolder) return false;
        var line = Lines[Row];
        var next = Col < line.Length ? line[Col] : '\0';
        var prev = Col > 0 ? line[Col - 1] : '\0';
        if (key is "<BS>" or "<C-h>")
        {
            if (prev != '\0' && next != '\0' && (Openers.IndexOf(prev) is var o and >= 0 && Closers[o] == next || prev is '"' or '\'' or '`' && next == prev))
            {
                Lines[Row] = line.Remove(Col - 1, 2);
                Col--;
                return true;
            }
            return false;
        }
        if (key is "<CR>" && prev != '\0' && Openers.IndexOf(prev) is var oo and >= 0 && Closers[oo] == next)
        {
            // between { and }: the } goes down a line, the cursor in between one step in
            var indent = Indent(line);
            var step = ExpandTab ? new string(' ', ShiftWidth) : "\t";
            Lines[Row] = line[..Col].TrimEnd();
            Lines.Insert(Row + 1, indent + step);
            Lines.Insert(Row + 2, indent + line[Col..].TrimStart());
            Row++;
            Col = Lines[Row].Length;
            return true;
        }
        if (key.Length != 1) return false;
        var ch = key[0];
        if (Closers.Contains(ch) && next == ch) { Col++; return true; }
        if (Openers.IndexOf(ch) is var i and >= 0)
        {
            if (next != '\0' && !char.IsWhiteSpace(next) && !Closers.Contains(next) && next is not (',' or ';' or '"' or '\'')) return false;
            Lines[Row] = line[..Col] + ch + Closers[i] + line[Col..];
            Col++;
            return true;
        }
        if (ch is '"' or '\'' or '`')
        {
            if (next == ch) { Col++; return true; }
            if (Syntax.IsWord(prev) || Syntax.IsWord(next) || prev == ch) return false;
            if (ch == '\'' && Lang.Name is "text" or "markdown") return false;   // (it's an apostrophe in prose)
            if (ch == '`' && Lang.Name is not ("js" or "go" or "markdown" or "ps1")) return false;
            Lines[Row] = line[..Col] + ch + ch + line[Col..];
            Col++;
            return true;
        }
        return false;
    }

    // ── a folder's listing (netrw): pxd . , :e folder, :Explore ──

    private void OpenFolder(string dir)
    {
        IsFolder = true;
        Path = System.IO.Path.GetFullPath(dir);
        Lines = ["../"];
        try
        {
            var d = new DirectoryInfo(Path);
            Lines.AddRange(d.EnumerateDirectories().Where(x => (x.Attributes & FileAttributes.Hidden) == 0 || x.Name.StartsWith('.')).Select(x => x.Name + "/").Order(StringComparer.OrdinalIgnoreCase));
            Lines.AddRange(d.EnumerateFiles().Select(x => x.Name).Order(StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception e) { Error($"Can't list \"{Path}\": {e.Message}"); }
        Row = Lines.Count > 1 ? 1 : 0;
        Say($"\"{Path}\"  Enter opens, - goes up a folder");
    }

    /// <summary>In a folder's listing: Enter opens what's under the cursor, - goes up. Changes aren't allowed.</summary>
    private bool FolderKey(string key)
    {
        if (!IsFolder || Mode != Mode.Normal || _pending.Count > 0) return false;
        switch (key)
        {
            case "<CR>": case "l":
                {
                    var name = Lines[Row];
                    var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path!, name.TrimEnd('/')));
                    var from = Path!;
                    Open(target);
                    if (name == "../") { var back = System.IO.Path.GetFileName(from.TrimEnd('\\')) + "/"; var at = Lines.IndexOf(back); if (at >= 0) Row = at; }
                    return true;
                }
            case "-": case "h":
                {
                    var from = Path!;
                    var up = Directory.GetParent(from.TrimEnd('\\'))?.FullName;
                    if (up is null) return true;
                    Open(up);
                    var at = Lines.IndexOf(System.IO.Path.GetFileName(from.TrimEnd('\\')) + "/");
                    if (at >= 0) Row = at;
                    return true;
                }
            case "i": case "a": case "o": case "O": case "I": case "A": case "x": case "X": case "d": case "c": case "s": case "S": case "r": case "R": case "p": case "P": case "J": case "~": case ">": case "<": case "C": case "D": case ".": case "u": case "<C-r>": case "<Del>": case "g":
                if (key == "g") return false;
                Error("A folder's listing can't be changed: Enter opens, - goes up");
                return true;
        }
        return false;
    }

    // ── lastplace: where the cursor was in each file ──

    private static string PlacesFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "pxd", "places.txt");

    public void RestorePlace()
    {
        if (Path is null || IsFolder) return;
        try
        {
            if (!File.Exists(PlacesFile)) return;
            foreach (var line in File.ReadLines(PlacesFile))
            {
                var p = line.Split('\t');
                if (p.Length == 3 && string.Equals(p[0], Path, StringComparison.OrdinalIgnoreCase) && int.TryParse(p[1], out var r) && int.TryParse(p[2], out var c))
                {
                    Row = Math.Clamp(r, 0, Lines.Count - 1);
                    Col = Math.Clamp(c, 0, Math.Max(0, Lines[Row].Length - 1));
                    Top = Math.Max(0, Row - Height / 2);
                    return;
                }
            }
        }
        catch { }
    }

    public void SavePlace()
    {
        if (Path is null || IsFolder || !File.Exists(Path)) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PlacesFile)!);
            var keep = File.Exists(PlacesFile)
                ? File.ReadLines(PlacesFile).Where(l => !l.StartsWith(Path + "\t", StringComparison.OrdinalIgnoreCase)).Take(299).ToList()
                : [];
            keep.Insert(0, $"{Path}\t{Row}\t{Col}");
            File.WriteAllLines(PlacesFile, keep);
        }
        catch { }
    }

    // ── ~/.pxdrc: ":" commands run at the start (set rnu, set cc=100 …) ──

    public static string RcFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pxdrc");

    public void RunRc()
    {
        try
        {
            if (!File.Exists(RcFile)) return;
            var n = 0;
            foreach (var raw in File.ReadLines(RcFile))
            {
                n++;
                var line = raw.Trim().TrimStart(':');
                if (line.Length == 0 || line.StartsWith('"')) continue;
                Ex(line);
                if (MessageIsError) { Error($".pxdrc line {n}: {Message}"); return; }
            }
        }
        catch (Exception e) { Error(".pxdrc: " + e.Message); }
    }

    // ── for the status line ──

    public string FileType => IsFolder ? "folder" : Lang.Name == "text" && Path is null ? "" : Lang.Name;
    public string Encoding_ => _file is null ? "utf-8" : (_file.Encoding is UTF8Encoding ? "utf-8" : _file.Encoding.WebName) + (_file.Bom ? "-bom" : "");
    public string Format => _file?.NewLine == "\n" ? "unix" : "dos";

    /// <summary>Which match the cursor is on, of how many ([3/12]), as Neovim shows after a search.</summary>
    public (int At, int Of)? SearchCount()
    {
        if (!HlSearch || !ShowHighlight || LastSearch is null || IsFolder) return null;
        var re = Pattern(LastSearch);
        if (re is null) return null;
        int of = 0, at = 0;
        try
        {
            for (var r = 0; r < Lines.Count && r < 50000; r++)
            {
                foreach (System.Text.RegularExpressions.Match m in re.Matches(Lines[r]))
                {
                    if (m.Length == 0) continue;
                    of++;
                    if ((r, m.Index).CompareTo((Row, Col)) <= 0) at = of;
                    if (of >= 9999) return (at, of);
                }
            }
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { return null; }
        return of == 0 ? null : (Math.Max(1, at), of);
    }

    /// <summary>The bracket under the cursor and its partner (for showing both).</summary>
    public ((int Row, int Col) A, (int Row, int Col) B)? BracketPair()
    {
        if (!MatchParen || Mode is Mode.Command) return null;
        var line = Lines[Row];
        var c = Col;
        if (Mode is Mode.Insert or Mode.Replace && (c >= line.Length || "()[]{}".IndexOf(line[c]) < 0) && c > 0) c--;   // (typing: the one just before the cursor)
        if (c >= line.Length || "()[]{}".IndexOf(line[c]) < 0) return null;
        var (r0, c0) = (Row, Col);
        Col = c;
        var m = Match();
        (Row, Col) = (r0, c0);
        return m is { } p ? ((Row, c), p) : null;
    }

    /// <summary>Command-line Tab: file names after :e, :w, :saveas, :r; option names after :set.</summary>
    private void CompleteCommandLine(bool back)
    {
        if (_completions is { Count: > 0 } list && CommandLine == _completedTo)
        {
            _completionAt = (_completionAt + (back ? -1 : 1) + list.Count) % list.Count;
            CommandLine = _completionBase + list[_completionAt];
            _completedTo = CommandLine;
            return;
        }
        var line = CommandLine;
        var space = line.LastIndexOf(' ');
        if (space < 0) return;
        var cmd = line[..line.IndexOf(' ')].TrimEnd('!');
        var word = line[(space + 1)..];
        List<string> found;
        if (cmd is "set" or "se")
        {
            found = [.. new[] { "number", "relativenumber", "cursorline", "syntax", "autopairs", "indentguides", "hlsearch", "ignorecase", "smartcase", "expandtab", "tabstop=", "shiftwidth=", "scrolloff=", "colorcolumn=", "list", "fileformat=", "matchparen", "yankflash" }
                .Select(o => word.StartsWith("no") && !o.EndsWith('=') ? "no" + o : o).Where(o => o.StartsWith(word, StringComparison.OrdinalIgnoreCase))];
        }
        else if (cmd is "e" or "edit" or "w" or "write" or "sav" or "saveas" or "r" or "read" or "cd" or "Ex" or "Explore")
        {
            var expanded = word.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + word[1..] : word;
            var dirPart = System.IO.Path.GetDirectoryName(expanded) ?? "";
            var namePart = System.IO.Path.GetFileName(expanded);
            var dir = dirPart.Length == 0 ? Environment.CurrentDirectory : System.IO.Path.GetFullPath(dirPart);
            try
            {
                var shown = word[..(word.Length - namePart.Length)];
                found = [.. new DirectoryInfo(dir).EnumerateFileSystemInfos(namePart + "*")
                    .OrderBy(f => f is FileInfo).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(f => shown + f.Name + (f is DirectoryInfo ? "\\" : "")).Take(500)];
            }
            catch { found = []; }
        }
        else return;
        if (found.Count == 0) { Error("E480: No match"); return; }
        _completions = found;
        _completionAt = back ? found.Count - 1 : 0;
        _completionBase = line[..(space + 1)];
        CommandLine = _completionBase + found[_completionAt];
        _completedTo = CommandLine;
        if (found.Count > 1) Say(string.Join("  ", found.Take(12)) + (found.Count > 12 ? "  …" : ""));
    }

    private List<string>? _completions;
    private int _completionAt;
    private string _completionBase = "", _completedTo = "";
}

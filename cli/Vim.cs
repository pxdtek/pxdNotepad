using System.Text;
using System.Text.RegularExpressions;
using pxdNotepad.Data;

namespace pxdVim;

public enum Mode { Normal, Insert, Replace, Visual, VisualLine, Command }

/// <summary>
/// The editor itself, without a screen: keys go in (<see cref="Feed"/>, as "x", "&lt;Esc&gt;", "&lt;C-r&gt;"…), the
/// text, cursor and mode change. Vim's ways: counts, operators with motions and text objects, registers, visual
/// mode, undo/redo, ".", search, and the usual ":" commands.
/// </summary>
public sealed partial class Vim
{
    public List<string> Lines = [""];
    public int Row, Col;
    public Mode Mode = Mode.Normal;
    public string? Path;
    private TextFile? _file;
    public bool Dirty;
    public bool Quit;
    public string Message = "";
    public bool MessageIsError;
    public string CommandLine = "";   // what's typed after ":", "/" or "?"
    public char CommandKind = ':';
    public int Top, Left;             // first line and column shown
    public int Height = 20, Width = 80;
    public bool Number, RelativeNumber, IgnoreCase, SmartCase = false, HlSearch = true, ExpandTab;
    public int TabStop = 8, ShiftWidth = 8;
    public string? LastSearch;
    private bool _searchBack;
    public bool ShowHighlight = true;
    public int AnchorRow, AnchorCol;  // visual mode's other end
    private readonly List<string> _pending = [];
    private int _wantCol = -1;        // the column j and k try to keep

    // registers: "" the unnamed one, a–z, 0 (last yank), + and * (the Windows clipboard)
    private readonly Dictionary<char, (string Text, bool Lines)> _regs = [];

    public static Func<string?> ClipboardGet = () => null;
    public static Action<string> ClipboardSet = _ => { };

    // ── files ──

    public void Open(string? path)
    {
        if (path is not null) path = System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.StartsWith('~') ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..] : path));
        Path = path;
        _file = null;
        Lines = [""];
        Row = Col = Top = Left = 0;
        Dirty = false;
        IsFolder = false;
        _undo.Clear();
        _redo.Clear();
        try { OpenFile(path); }
        finally { FileOpened(); }
    }

    private void OpenFile(string? path)
    {
        if (path is null) return;
        if (Directory.Exists(path)) { OpenFolder(path); return; }
        if (!File.Exists(path)) { Say($"\"{Show(path)}\" [New]"); return; }
        try
        {
            _file = TextFile.Read(path);
            Lines = [.. _file.Text.Split('\n')];
            Say($"\"{Show(path)}\" {Lines.Count}L, {new FileInfo(path).Length}B{(_file.ReadOnly ? " [readonly]" : "")}");
        }
        catch (Exception e)
        {
            Error($"Can't read \"{Show(path)}\": {e.Message}");
        }
    }

    private static string Show(string path) => System.IO.Path.GetFileName(path) is { Length: > 0 } n ? path.Length > 60 ? n : path : path;

    public bool Write(string? path = null, bool force = false)
    {
        var target = path ?? Path;
        if (target is null) { Error("E32: No file name"); return false; }
        if (IsFolder && path is null) { Error("A folder's listing can't be saved"); return false; }
        target = System.IO.Path.GetFullPath(target);
        if (_file is { ReadOnly: true } && target == Path && !force) { Error("E45: 'readonly' option is set (add ! to override)"); return false; }
        try
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(target));
            if (dir is not null && !Directory.Exists(dir)) { Error($"E212: Can't open file for writing: no folder {dir}"); return false; }
            var file = _file is not null && target == Path
                ? _file
                : File.Exists(target)
                    ? TextFile.Read(target)
                    : new TextFile { Path = target, Text = "", Encoding = new UTF8Encoding(false), NewLine = "\r\n", EndsWithNewLine = true };
            if (file.Path != target) file = new TextFile { Path = target, Text = "", Encoding = file.Encoding, Bom = file.Bom, NewLine = file.NewLine, EndsWithNewLine = file.EndsWithNewLine };
            if (file.ReadOnly && force) File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
            var isNew = !File.Exists(target);
            file.Save(string.Join('\n', Lines));
            if (target == Path || Path is null || IsFolder)
            {
                if (Path != target) { Path = target; IsFolder = false; Lang = Syntax.For(Path); Branch = Git.Branch(Path); Signs = null; }
                Path = target;
                _file = TextFile.Read(target);
                Dirty = false;
            }
            Say($"\"{Show(target)}\"{(isNew ? " [New]" : "")} {Lines.Count}L, {new FileInfo(target).Length}B written");
            return true;
        }
        catch (Exception e)
        {
            Error($"Can't write \"{Show(target)}\": {e.Message}");
            return false;
        }
    }

    public void Say(string m) { Message = m; MessageIsError = false; }
    public void Error(string m) { Message = m; MessageIsError = true; }

    public string Text => string.Join('\n', Lines);

    // ── undo ──

    private sealed record Snap(string[] Lines, int Row, int Col);
    private readonly Stack<Snap> _undo = new(), _redo = new();
    private bool _inChange;

    /// <summary>Before a change: what's there now can come back with u (one step per change).</summary>
    private void Remember()
    {
        if (_inChange) return;
        _undo.Push(new Snap([.. Lines], Row, Col));
        if (_undo.Count > 1000) Trim();
        _redo.Clear();
        _inChange = true;
    }

    private void Trim()
    {
        var keep = _undo.Take(800).Reverse().ToList();
        _undo.Clear();
        foreach (var s in keep) _undo.Push(s);
    }

    private void Done() { _inChange = false; Dirty = true; }

    private void Undo(int n)
    {
        var did = 0;
        for (; did < n && _undo.TryPop(out var s); did++)
        {
            _redo.Push(new Snap([.. Lines], Row, Col));
            Lines = [.. s.Lines];
            (Row, Col) = (s.Row, s.Col);
        }
        if (did == 0) Say("Already at oldest change");
        else { Dirty = true; Say($"{did} change{(did == 1 ? "" : "s")} undone"); }
        Clamp();
    }

    private void Redo(int n)
    {
        var did = 0;
        for (; did < n && _redo.TryPop(out var s); did++)
        {
            _undo.Push(new Snap([.. Lines], Row, Col));
            Lines = [.. s.Lines];
            (Row, Col) = (s.Row, s.Col);
        }
        if (did == 0) Say("Already at newest change");
        else { Dirty = true; Say($"{did} change{(did == 1 ? "" : "s")} redone"); }
        Clamp();
    }

    // ── keys ──

    /// <summary>Splits "dw3jx&lt;Esc&gt;:wq&lt;CR&gt;" into keys.</summary>
    public static List<string> Keys(string s)
    {
        var list = new List<string>();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '<' && s.IndexOf('>', i + 1) is var e and > 0 && e - i <= 8 && e > i + 1)
            {
                list.Add(s[i..(e + 1)]);
                i = e;
            }
            else list.Add(s[i].ToString());
        }
        return list;
    }

    public void FeedAll(string keys) { foreach (var k in Keys(keys)) Feed(k); }

    // "." : the keys of the last change, and those being recorded now
    private List<string> _lastChange = [];
    private List<string>? _recording;
    private bool _replaying;

    public void Feed(string key)
    {
        if (FolderKey(key)) { Clamp(); return; }
        if (!_replaying && _recording is not null) _recording.Add(key);
        switch (Mode)
        {
            case Mode.Insert:
            case Mode.Replace:
                InsertKey(key);
                break;
            case Mode.Command:
                CommandKey(key);
                break;
            default:
                _pending.Add(key);
                var r = Mode == Mode.Normal ? NormalCommand(_pending) : VisualCommand(_pending);
                if (r != Need.More) _pending.Clear();
                break;
        }
        Clamp();
        if (_recording is not null && Mode is Mode.Normal && _pending.Count == 0)
        {
            if (!_replaying && _recordingIsChange) _lastChange = _recording;
            _recording = null;
        }
    }

    public string Pending => string.Concat(_pending);

    private enum Need { More, Done, Bad }
    private bool _recordingIsChange;
    private int _depth;

    private void StartRecording(List<string> keys)
    {
        if (_replaying) return;
        _recording = [.. keys];
        _recordingIsChange = true;
    }

    // ── normal mode ──

    private Need NormalCommand(List<string> k)
    {
        var i = 0;
        char reg = '"';
        if (k[i] == "\"")
        {
            if (k.Count < 2) return Need.More;
            reg = k[1].Length == 1 ? k[1][0] : '"';
            i = 2;
            if (k.Count <= i) return Need.More;
        }
        var count = ReadCount(k, ref i, out var more);
        if (more) return Need.More;
        if (i >= k.Count) return Need.More;
        var n = Math.Max(1, count);
        var c = k[i];

        // operators: d c y > < g~ gu gU
        string? op = c switch { "d" or "c" or "y" or ">" or "<" => c, _ => null };
        if (c == "g" && i + 1 < k.Count && k[i + 1] is "~" or "u" or "U" or "c") { op = "g" + k[i + 1]; i++; }
        else if (c == "g" && i + 1 >= k.Count) return Need.More;
        if (op is not null)
        {
            var j = i + 1;
            if (j >= k.Count) return Need.More;
            var count2 = ReadCount(k, ref j, out more);
            if (more || j >= k.Count) return Need.More;
            // vim-surround: ds( cs"' ys{motion}) yss)
            if (k[j] == "s" && op is "d" or "c" or "y") return Surround(op, k, j, Math.Max(1, count) * Math.Max(1, count2));
            var total = Math.Max(1, count) * Math.Max(1, count2);
            // doubled: dd, cc, yy, >>, <<, g~~, guu, gUU
            if (k[j] == op[^1..] || (op.Length == 2 && k[j] == op[1..]))
            {
                var last = Math.Min(Lines.Count - 1, Row + total - 1);
                if (op is "c" or "d" or "y" or ">" or "<" or "g~" or "gu" or "gU" or "gc") ApplyOp(op, reg, Row, 0, last, Lines[last].Length, true, k);
                return Need.Done;
            }
            var m = Motion(k, ref j, total, op);
            if (m.Need != Need.Done) return m.Need;
            var (r1, c1, r2, c2) = (Row, Col, m.Row, m.Col);
            if (m.TextObject) (r1, c1) = (m.FromRow, m.FromCol);
            if ((r2, c2).CompareTo((r1, c1)) < 0) (r1, c1, r2, c2) = (r2, c2, r1, c1);
            if (!m.Lines && !m.Inclusive)
            {
                // exclusive: the end isn't part of it; a motion that ends at the start of a line stops at the end of the one before
                if (c2 == 0 && r2 > r1) { r2--; c2 = Lines[r2].Length - 1; }
                else c2--;
                if (r1 == r2 && c2 < c1) { if (op == "c") StartInsertAt(r1, c1, k); return Need.Done; }
            }
            ApplyOp(op, reg, r1, c1, r2, m.Lines ? Lines[r2].Length : c2, m.Lines, k);
            return Need.Done;
        }

        switch (c)
        {
            case "<Esc>": case "<C-c>": return Need.Done;
            case "i": Remember(); StartRecording(k); Mode = Mode.Insert; Typed(n); return Need.Done;
            case "a": Remember(); StartRecording(k); Mode = Mode.Insert; Typed(n); if (Lines[Row].Length > 0) Col++; return Need.Done;
            case "I": Remember(); StartRecording(k); Mode = Mode.Insert; Typed(n); Col = FirstNonBlank(Row); return Need.Done;
            case "A": Remember(); StartRecording(k); Mode = Mode.Insert; Typed(n); Col = Lines[Row].Length; return Need.Done;
            case "o": case "O":
                Remember(); StartRecording(k);
                var indent = Indent(Lines[Row]);
                var at = c == "o" ? Row + 1 : Row;
                Lines.Insert(at, indent);
                Row = at; Col = indent.Length; Mode = Mode.Insert;
                return Need.Done;
            case "v": Mode = Mode.Visual; (AnchorRow, AnchorCol) = (Row, Col); return Need.Done;
            case "V": Mode = Mode.VisualLine; (AnchorRow, AnchorCol) = (Row, Col); return Need.Done;
            case ":": Mode = Mode.Command; CommandKind = ':'; CommandLine = count > 0 ? $".,.+{count - 1}" : ""; return Need.Done;
            case "/": case "?": Mode = Mode.Command; CommandKind = c[0]; CommandLine = ""; return Need.Done;
            case "u": Undo(n); return Need.Done;
            case "<C-r>": Redo(n); return Need.Done;
            case ".":
                if (_lastChange.Count == 0 || _lastChange.Contains(".") || _depth > 4) return Need.Done;
                var again = _lastChange.ToList();
                if (count > 0)
                {
                    // a new count replaces the one it had
                    var at2 = again[0] == "\"" ? 2 : 0;
                    while (at2 < again.Count && again[at2].Length == 1 && char.IsDigit(again[at2][0]) && !(again[at2] == "0" && at2 == 0)) again.RemoveAt(at2);
                    again.Insert(at2, count.ToString());
                }
                _pending.Clear();   // (the "." itself isn't part of what's played again)
                _replaying = true;
                _depth++;
                try { foreach (var key in again) Feed(key); }
                finally { _replaying = false; _depth--; }
                return Need.Done;
            case "x": case "<Del>":
                if (Lines[Row].Length == 0) return Need.Done;
                ApplyOp("d", reg, Row, Col, Row, Math.Min(Lines[Row].Length, Col + n) - 1, false, k);
                return Need.Done;
            case "X":
                if (Col == 0) return Need.Done;
                ApplyOp("d", reg, Row, Math.Max(0, Col - n), Row, Col - 1, false, k);
                return Need.Done;
            case "D": { var last = Math.Min(Lines.Count - 1, Row + n - 1); ApplyOp("d", reg, Row, Col, last, Lines[last].Length - 1, false, k); return Need.Done; }
            case "C": { var last = Math.Min(Lines.Count - 1, Row + n - 1); ApplyOp("c", reg, Row, Col, last, Lines[last].Length - 1, false, k); return Need.Done; }
            case "s": ApplyOp("c", reg, Row, Col, Row, Math.Min(Lines[Row].Length, Col + n) - 1, false, k); return Need.Done;
            case "S": { var last = Math.Min(Lines.Count - 1, Row + n - 1); ApplyOp("c", reg, Row, 0, last, Lines[last].Length, true, k); return Need.Done; }
            case "Y": { var last = Math.Min(Lines.Count - 1, Row + n - 1); ApplyOp("y", reg, Row, 0, last, Lines[last].Length, true, k); return Need.Done; }
            case "p": case "P": Put(reg, c == "P", n, k); return Need.Done;
            case "J":
                if (Row >= Lines.Count - 1) return Need.Done;
                Remember(); StartRecording(k);
                for (var t = 0; t < Math.Max(1, n - 1) && Row < Lines.Count - 1; t++) JoinBelow(true);
                Done();
                return Need.Done;
            case "r":
                if (k.Count <= i + 1) return Need.More;
                var ch = KeyChar(k[i + 1]);
                if (ch is null || Col + n > Lines[Row].Length) return Need.Done;
                Remember(); StartRecording(k);
                if (ch == '\n')
                {
                    Lines[Row] = Lines[Row].Remove(Col, n);
                    Lines.Insert(Row + 1, Lines[Row][Col..]);
                    Lines[Row] = Lines[Row][..Col];
                    Row++; Col = 0;
                }
                else
                {
                    Lines[Row] = Lines[Row][..Col] + new string(ch.Value, n) + Lines[Row][(Col + n)..];
                    Col += n - 1;
                }
                Done();
                return Need.Done;
            case "R": Remember(); StartRecording(k); Mode = Mode.Replace; _replaced.Clear(); return Need.Done;
            case "~":
                if (Lines[Row].Length == 0) return Need.Done;
                Remember(); StartRecording(k);
                var end = Math.Min(Lines[Row].Length, Col + n);
                Lines[Row] = Lines[Row][..Col] + Toggle(Lines[Row][Col..end]) + Lines[Row][end..];
                Col = Math.Min(end, Lines[Row].Length - 1);
                Done();
                return Need.Done;
            case "Z":
                if (k.Count <= i + 1) return Need.More;
                if (k[i + 1] == "Z") Ex("x");
                else if (k[i + 1] == "Q") Ex("q!");
                return Need.Done;
            case "z":
                if (k.Count <= i + 1) return Need.More;
                Top = k[i + 1] switch { "z" or "." => Math.Max(0, Row - Height / 2), "t" or "<CR>" => Row, "b" or "-" => Math.Max(0, Row - Height + 1), _ => Top };
                return Need.Done;
            case "<C-d>": Scroll(Math.Max(1, Height / 2), true); return Need.Done;
            case "<C-u>": Scroll(-Math.Max(1, Height / 2), true); return Need.Done;
            case "<C-f>": case "<PageDown>": Scroll(Math.Max(1, Height - 2), true); return Need.Done;
            case "<C-b>": case "<PageUp>": Scroll(-Math.Max(1, Height - 2), true); return Need.Done;
            case "<C-e>": Top = Math.Min(Lines.Count - 1, Top + n); if (Row < Top) Row = Top; return Need.Done;
            case "<C-y>": Top = Math.Max(0, Top - n); if (Row >= Top + Height) Row = Top + Height - 1; return Need.Done;
            case "<C-g>": Say($"\"{(Path is null ? "[No Name]" : Show(Path))}\"{(Dirty ? " [Modified]" : "")} {Lines.Count} line{(Lines.Count == 1 ? "" : "s")} --{(Row + 1) * 100 / Lines.Count}%--"); return Need.Done;
            case "<C-l>": return Need.Done;
            case "&": Ex("s"); return Need.Done;
        }

        var mv = Motion(k, ref i, n, null);
        if (mv.Need == Need.More) return Need.More;
        if (mv.Need == Need.Bad) return Need.Bad;
        if (mv.TextObject) return Need.Bad;
        var keepCol = c is "j" or "k" or "<Up>" or "<Down>" or "<C-n>" or "<C-p>" or "+" or "-" or "<CR>";
        Row = mv.Row;
        Col = mv.Col;
        if (!keepCol || mv.FirstNonBlank) _wantCol = c == "$" || c == "<End>" ? int.MaxValue : -1;
        return Need.Done;
    }

    private static int ReadCount(List<string> k, ref int i, out bool more)
    {
        more = false;
        var n = 0;
        while (i < k.Count && k[i].Length == 1 && char.IsDigit(k[i][0]) && !(k[i] == "0" && n == 0))
        {
            n = Math.Min(n * 10 + (k[i][0] - '0'), 100000);
            i++;
        }
        if (i >= k.Count && n > 0) more = true;
        return n;
    }

    private static char? KeyChar(string key) => key switch
    {
        { Length: 1 } => key[0],
        "<CR>" => '\n',
        "<Tab>" => '\t',
        "<Space>" => ' ',
        "<lt>" => '<',
        _ => null,
    };

    private void Scroll(int by, bool moveCursor)
    {
        var maxTop = Math.Max(0, Lines.Count - 1);
        Top = Math.Clamp(Top + by, 0, maxTop);
        if (moveCursor) Row = Math.Clamp(Row + by, 0, Lines.Count - 1);
        Col = FirstNonBlank(Row);
    }

    private static string Toggle(string s) => string.Concat(s.Select(ch => char.IsUpper(ch) ? char.ToLowerInvariant(ch) : char.ToUpperInvariant(ch)));

    public static string Indent(string line) => line[..(line.Length - line.TrimStart(' ', '\t').Length)];
    public int FirstNonBlank(int row) => Math.Min(Indent(Lines[row]).Length, Math.Max(0, Lines[row].Length - 1));

    private void JoinBelow(bool spaces)
    {
        var next = Lines[Row + 1];
        var cur = Lines[Row];
        if (spaces)
        {
            next = next.TrimStart(' ', '\t');
            cur = cur.TrimEnd(' ', '\t');
            var gap = cur.Length == 0 || next.Length == 0 || next.StartsWith(')') ? "" : " ";
            Col = cur.Length + (gap.Length > 0 ? 0 : -1);
            Lines[Row] = cur + gap + next;
            Col = Math.Max(0, cur.Length);
        }
        else
        {
            Col = cur.Length;
            Lines[Row] = cur + next;
        }
        Lines.RemoveAt(Row + 1);
    }

    /// <summary>Keeps the cursor on the text (and the view on the cursor).</summary>
    public void Clamp()
    {
        if (Lines.Count == 0) Lines.Add("");
        Row = Math.Clamp(Row, 0, Lines.Count - 1);
        var len = Lines[Row].Length;
        var max = Mode is Mode.Insert or Mode.Replace || (Mode is Mode.Visual && len > 0) ? len : Math.Max(0, len - 1);
        if (Mode == Mode.Visual) max = Math.Max(0, len - 1);
        Col = Math.Clamp(Col, 0, Math.Max(0, max));
        if (Mode is Mode.Insert or Mode.Replace) Col = Math.Clamp(Col, 0, len);
        var so = Math.Min(ScrollOff, (Height - 1) / 2);
        if (Row < Top + so) Top = Math.Max(0, Row - so);
        if (Row >= Top + Height - so) Top = Math.Max(Row - Height + 1, Math.Min(Row - Height + 1 + so, Lines.Count - Height));
        if (Row < Top) Top = Row;
        var screenCol = ScreenCol(Row, Col);
        var room = Math.Max(1, Width - Gutter());
        if (screenCol < Left) Left = screenCol;
        if (screenCol >= Left + room) Left = screenCol - room + 1;
    }

    public int Gutter() => NumberWidth() + (Signs is not null ? 2 : 0);
    public int NumberWidth() => Number || RelativeNumber ? Math.Max(3, Lines.Count.ToString().Length) + 1 : 0;

    /// <summary>Where a character is on the screen line (tabs take up to the next tab stop).</summary>
    public int ScreenCol(int row, int col)
    {
        var line = Lines[row];
        var x = 0;
        for (var i = 0; i < col && i < line.Length; i++) x = line[i] == '\t' ? (x / TabStop + 1) * TabStop : x + 1;
        return x;
    }

    // ── putting ──

    private void Put(char reg, bool before, int n, List<string> k)
    {
        if (!_regs.TryGetValue(reg, out var r))
        {
            if (reg is '+' or '*' && ClipboardGet() is { } clip) r = (clip.Replace("\r\n", "\n"), clip.EndsWith('\n'));
            else { Error($"E353: Nothing in register {(reg == '"' ? "\"" : reg.ToString())}"); return; }
        }
        if (reg is '+' or '*' && ClipboardGet() is { } fresh) r = (fresh.Replace("\r\n", "\n"), fresh.EndsWith('\n'));
        Remember(); StartRecording(k);
        if (r.Lines)
        {
            var lines = r.Text.TrimEnd('\n').Split('\n');
            var at = before ? Row : Row + 1;
            for (var t = 0; t < n; t++) Lines.InsertRange(at, lines);
            Row = at;
            Col = FirstNonBlank(Row);
        }
        else
        {
            var text = string.Concat(Enumerable.Repeat(r.Text, n));
            var at = before || Lines[Row].Length == 0 ? Col : Col + 1;
            InsertText(Row, at, text, out var endRow, out var endCol);
            if (text.Contains('\n')) Col = at;
            else { Row = endRow; Col = Math.Max(0, endCol - 1); }
        }
        Done();
    }

    /// <summary>Puts text (with \n in it) at a place; says where it ends.</summary>
    private void InsertText(int row, int col, string text, out int endRow, out int endCol)
    {
        var line = Lines[row];
        col = Math.Min(col, line.Length);
        var parts = text.Split('\n');
        if (parts.Length == 1)
        {
            Lines[row] = line[..col] + text + line[col..];
            (endRow, endCol) = (row, col + text.Length);
            return;
        }
        var tail = line[col..];
        Lines[row] = line[..col] + parts[0];
        for (var p = 1; p < parts.Length; p++) Lines.Insert(row + p, parts[p]);
        endRow = row + parts.Length - 1;
        endCol = Lines[endRow].Length;
        Lines[endRow] += tail;
    }

    // ── operators ──

    private string Get(int r1, int c1, int r2, int c2, bool lines)
    {
        if (lines) return string.Join('\n', Lines.GetRange(r1, r2 - r1 + 1)) + "\n";
        if (r1 == r2) return Lines[r1].Length == 0 ? "" : Lines[r1][c1..Math.Min(Lines[r1].Length, c2 + 1)];
        var sb = new StringBuilder(Lines[r1][Math.Min(c1, Lines[r1].Length)..]);
        for (var r = r1 + 1; r < r2; r++) sb.Append('\n').Append(Lines[r]);
        sb.Append('\n').Append(Lines[r2][..Math.Min(Lines[r2].Length, c2 + 1)]);
        if (c2 >= Lines[r2].Length) sb.Append('\n');   // (up to and including the end of the line)
        return sb.ToString();
    }

    private void Cut(int r1, int c1, int r2, int c2, bool lines)
    {
        if (lines)
        {
            Lines.RemoveRange(r1, r2 - r1 + 1);
            if (Lines.Count == 0) Lines.Add("");
            Row = Math.Min(r1, Lines.Count - 1);
            Col = FirstNonBlank(Row);
            return;
        }
        var head = Lines[r1][..Math.Min(c1, Lines[r1].Length)];
        var tail = c2 + 1 < Lines[r2].Length ? Lines[r2][(c2 + 1)..] : "";
        // through the end of the last line (its line break too): the next line joins on
        if (c2 >= Lines[r2].Length && Lines[r2].Length > 0 && r2 + 1 < Lines.Count) { tail = Lines[r2 + 1]; r2++; }
        Lines.RemoveRange(r1, r2 - r1 + 1);
        Lines.Insert(r1, head + tail);
        Row = r1;
        Col = c1;
    }
    private void Keep(char reg, string text, bool lines, bool yank)
    {
        if (reg == '_') return;
        var v = (text, lines);
        if (reg is '+' or '*') { ClipboardSet(text.Replace("\n", "\r\n")); return; }
        if (char.IsAsciiLetterUpper(reg) && _regs.TryGetValue(char.ToLowerInvariant(reg), out var old)) v = (old.Text + text, old.Lines || lines);
        _regs['"'] = v;
        if (char.IsAsciiLetter(reg)) _regs[char.ToLowerInvariant(reg)] = v;
        if (yank) _regs['0'] = v;
    }

    private void ApplyOp(string op, char reg, int r1, int c1, int r2, int c2, bool lines, List<string> k)
    {
        if (op != "y") { Remember(); StartRecording(k); }
        switch (op)
        {
            case "gc":
                ToggleComment(r1, r2);
                Done();
                return;
            case "y":
                Keep(reg, Get(r1, c1, r2, c2, lines), lines, true);
                if (HighlightYank) { Flash = (r1, c1, r2, c2, lines); FlashUntil = Environment.TickCount64 + 180; }
                Row = r1;
                Col = lines ? Col : c1;
                var count = lines ? r2 - r1 + 1 : 0;
                if (count > 2) Say($"{count} lines yanked");
                return;
            case "d":
                Keep(reg, Get(r1, c1, r2, c2, lines), lines, false);
                if (lines && r2 - r1 + 1 > 2) Say($"{r2 - r1 + 1} fewer lines");
                Cut(r1, c1, r2, c2, lines);
                Done();
                return;
            case "c":
                Keep(reg, Get(r1, c1, r2, c2, lines), lines, false);
                if (lines)
                {
                    var indent = Indent(Lines[r1]);
                    Lines.RemoveRange(r1, r2 - r1 + 1);
                    Lines.Insert(r1, indent);
                    Row = r1;
                    Col = indent.Length;
                }
                else Cut(r1, c1, r2, c2, false);
                Mode = Mode.Insert;
                return;
            case ">": case "<":
                for (var r = r1; r <= r2; r++)
                {
                    if (Lines[r].Length == 0) continue;
                    if (op == ">") Lines[r] = (ExpandTab ? new string(' ', ShiftWidth) : ShiftWidth % TabStop == 0 ? new string('\t', ShiftWidth / TabStop) : new string(' ', ShiftWidth)) + Lines[r];
                    else
                    {
                        var take = 0;
                        var width = 0;
                        while (take < Lines[r].Length && width < ShiftWidth && Lines[r][take] is ' ' or '\t')
                        {
                            width = Lines[r][take] == '\t' ? (width / TabStop + 1) * TabStop : width + 1;
                            take++;
                        }
                        Lines[r] = Lines[r][take..];
                    }
                }
                Row = r1;
                Col = FirstNonBlank(r1);
                if (r2 > r1) Say($"{r2 - r1 + 1} lines {op}ed 1 time");
                Done();
                return;
            default:   // g~ gu gU
                Func<string, string> f = op switch { "gu" => s => s.ToLowerInvariant(), "gU" => s => s.ToUpperInvariant(), _ => Toggle };
                for (var r = r1; r <= r2; r++)
                {
                    var from = lines || r > r1 ? 0 : Math.Min(c1, Lines[r].Length);
                    var to = lines || r < r2 ? Lines[r].Length : Math.Min(Lines[r].Length, c2 + 1);
                    Lines[r] = Lines[r][..from] + f(Lines[r][from..to]) + Lines[r][to..];
                }
                Row = r1;
                Col = lines ? FirstNonBlank(r1) : c1;
                Done();
                return;
        }
    }

    private void StartInsertAt(int r, int c, List<string> k)
    {
        Remember(); StartRecording(k);
        (Row, Col) = (r, c);
        Mode = Mode.Insert;
    }

    // ── insert mode ──

    private readonly Stack<char?> _replaced = new();
    private List<string>? _typed;
    private int _typedTimes;

    private void Typed(int times)
    {
        _typedTimes = times;
        _typed = times > 1 ? [] : null;
    }

    private void InsertKey(string key)
    {
        if (_typed is not null && key is not ("<Esc>" or "<C-c>" or "<C-[>")) _typed.Add(key);
        if (PairKey(key)) return;
        var line = Lines[Row];
        switch (key)
        {
            case "<Esc>": case "<C-c>": case "<C-[>":
                // "3ix<Esc>": what was typed goes in twice more
                if (_typedTimes > 1 && _typed is { Count: > 0 } typed)
                {
                    var times = _typedTimes;
                    _typedTimes = 0;
                    _typed = null;
                    for (var t = 1; t < times; t++) foreach (var tk in typed) InsertKey(tk);
                }
                _typed = null;
                _typedTimes = 0;
                Mode = Mode.Normal;
                Col = Math.Max(0, Col - 1);
                Done();
                _wantCol = -1;
                return;
            case "<CR>": case "<C-j>": case "<C-m>":
                var indent = Indent(line);
                if (line.Trim().Length == 0 && Col >= line.Length) { Lines[Row] = ""; indent = indent[..Math.Min(indent.Length, line.Length)]; }
                Lines[Row] = line[..Col];
                Lines.Insert(Row + 1, indent + line[Col..].TrimStart(' ', '\t'));
                if (Lines[Row].Trim().Length == 0 && Lines[Row].Length > 0 && Col == line.Length) Lines[Row] = "";
                Row++;
                Col = indent.Length;
                return;
            case "<BS>": case "<C-h>":
                if (Mode == Mode.Replace)
                {
                    if (Col == 0 || !_replaced.TryPop(out var was)) { Col = Math.Max(0, Col - 1); return; }
                    Col--;
                    Lines[Row] = was is { } w ? line[..Col] + w + line[(Col + 1)..] : line.Remove(Col, 1);
                    return;
                }
                if (Col > 0) { Lines[Row] = line.Remove(Col - 1, 1); Col--; }
                else if (Row > 0) { Row--; Col = Lines[Row].Length; Lines[Row] += line; Lines.RemoveAt(Row + 1); }
                return;
            case "<Del>":
                if (Col < line.Length) Lines[Row] = line.Remove(Col, 1);
                else if (Row < Lines.Count - 1) { Lines[Row] += Lines[Row + 1]; Lines.RemoveAt(Row + 1); }
                return;
            case "<C-w>":
                var start = Col;
                while (start > 0 && char.IsWhiteSpace(line[start - 1])) start--;
                var cls = start > 0 ? Class(line[start - 1], false) : 0;
                while (start > 0 && Class(line[start - 1], false) == cls && cls != 0) start--;
                Lines[Row] = line[..start] + line[Col..];
                Col = start;
                return;
            case "<C-u>":
                var keep = Indent(line).Length < Col ? Indent(line).Length : 0;
                Lines[Row] = line[..keep] + line[Col..];
                Col = keep;
                return;
            case "<Left>": Col = Math.Max(0, Col - 1); return;
            case "<Right>": Col = Math.Min(line.Length, Col + 1); return;
            case "<Up>": if (Row > 0) { Row--; Col = Math.Min(Col, Lines[Row].Length); } return;
            case "<Down>": if (Row < Lines.Count - 1) { Row++; Col = Math.Min(Col, Lines[Row].Length); } return;
            case "<Home>": Col = 0; return;
            case "<End>": Col = line.Length; return;
            case "<Tab>":
                Type(ExpandTab ? new string(' ', ShiftWidth - ScreenCol(Row, Col) % ShiftWidth) : "\t");
                return;
            case "<Insert>": Mode = Mode == Mode.Insert ? Mode.Replace : Mode.Insert; return;
        }
        if (KeyChar(key) is { } ch && ch != '\n') Type(ch.ToString());
    }

    private void Type(string s)
    {
        var line = Lines[Row];
        if (Mode == Mode.Replace)
        {
            foreach (var ch in s)
            {
                line = Lines[Row];
                _replaced.Push(Col < line.Length ? line[Col] : null);
                Lines[Row] = Col < line.Length ? line[..Col] + ch + line[(Col + 1)..] : line + ch;
                Col++;
            }
            return;
        }
        Lines[Row] = line[..Col] + s + line[Col..];
        Col += s.Length;
    }
}

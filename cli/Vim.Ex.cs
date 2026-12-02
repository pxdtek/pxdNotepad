using System.Text.RegularExpressions;

namespace pxdVim;

public sealed partial class Vim
{
    // ── visual mode ──

    private Need VisualCommand(List<string> k)
    {
        var i = 0;
        char reg = '"';
        if (k[0] == "\"")
        {
            if (k.Count < 2) return Need.More;
            reg = k[1][0];
            i = 2;
            if (k.Count <= i) return Need.More;
        }
        var count = ReadCount(k, ref i, out var more);
        if (more || i >= k.Count) return Need.More;
        var n = Math.Max(1, count);
        var c = k[i];
        var lines = Mode == Mode.VisualLine;
        var ((r1, c1), (r2, c2)) = Ordered();
        if (lines) { c1 = 0; c2 = Lines[r2].Length; }
        else if (c2 >= Lines[r2].Length) c2 = Lines[r2].Length - 1 + (Lines[r2].Length == 0 ? 1 : 0);
        void Leave() => Mode = Mode.Normal;

        switch (c)
        {
            case "<Esc>": case "<C-c>": Leave(); return Need.Done;
            case "v": if (Mode == Mode.Visual) Leave(); else Mode = Mode.Visual; return Need.Done;
            case "V": if (Mode == Mode.VisualLine) Leave(); else Mode = Mode.VisualLine; return Need.Done;
            case "o": (Row, Col, AnchorRow, AnchorCol) = (AnchorRow, AnchorCol, Row, Col); return Need.Done;
            case "d": case "x": case "<Del>": case "X": case "D":
                Leave();
                ApplyOp("d", reg, r1, c1, r2, c2, lines || c is "X" or "D", k);
                return Need.Done;
            case "y": case "Y":
                Leave();
                ApplyOp("y", reg, r1, c1, r2, c2, lines || c == "Y", k);
                return Need.Done;
            case "c": case "s":
                Leave();
                ApplyOp("c", reg, r1, c1, r2, c2, lines, k);
                return Need.Done;
            case "S" when Surround_:
                {
                    if (k.Count <= i + 1) return Need.More;
                    if (SurroundPair(k[i + 1]) is not { } pair) { Leave(); return Need.Done; }
                    Leave();
                    Remember(); StartRecording(k);
                    AddSurround(r1, c1, r2, Math.Min(c2, Math.Max(0, Lines[r2].Length - 1)), lines, pair);
                    Done();
                    return Need.Done;
                }
            case "g" when k.Count > i + 1 && k[i + 1] == "c":
                Leave();
                Remember(); StartRecording(k);
                ToggleComment(r1, r2);
                Done();
                return Need.Done;
            case "C": case "S": case "R":
                Leave();
                ApplyOp("c", reg, r1, 0, r2, Lines[r2].Length, true, k);
                return Need.Done;
            case ">": case "<":
                Leave();
                for (var t = 0; t < n; t++) { ApplyOp(c, reg, r1, 0, r2, 0, true, k); _inChange = true; }
                Done();
                return Need.Done;
            case "~": case "u": case "U":
                Leave();
                ApplyOp(c == "~" ? "g~" : "g" + c, reg, r1, c1, r2, c2, lines, k);
                return Need.Done;
            case "J":
                Leave();
                Remember();
                Row = r1;
                for (var t = 0; t < Math.Max(1, r2 - r1) && Row < Lines.Count - 1; t++) JoinBelow(true);
                Done();
                return Need.Done;
            case "r":
                if (k.Count <= i + 1) return Need.More;
                if (KeyChar(k[i + 1]) is not { } ch || ch == '\n') { Leave(); return Need.Done; }
                Leave();
                Remember();
                for (var r = r1; r <= r2; r++)
                {
                    var a = lines || r > r1 ? 0 : c1;
                    var b = lines || r < r2 ? Lines[r].Length - 1 : Math.Min(c2, Lines[r].Length - 1);
                    if (b >= a) Lines[r] = Lines[r][..a] + new string(ch, b - a + 1) + Lines[r][(b + 1)..];
                }
                (Row, Col) = (r1, c1);
                Done();
                return Need.Done;
            case "p": case "P":
                {
                    if (!_regs.TryGetValue(reg, out var put) && !(reg is '+' or '*')) { Leave(); Error("E353: Nothing in register"); return Need.Done; }
                    Leave();
                    Remember();
                    var keep = put;
                    Cut(r1, c1, r2, c2, lines);
                    if (lines) Lines.Insert(r1, "");
                    (Row, Col) = (r1, Math.Max(0, c1 - 1));
                    _regs[reg] = keep;
                    _inChange = true;
                    if (lines && keep.Lines) { Lines.RemoveAt(r1); Row = r1; Put(reg, true, 1, k); }
                    else if (lines) { Lines.RemoveAt(r1); Lines.Insert(r1, ""); Col = 0; InsertText(r1, 0, keep.Text, out _, out _); Done(); }
                    else if (keep.Lines) { InsertText(r1, c1, "\n", out _, out _); Row = r1; Put(reg, false, 1, k); }
                    else { Col = c1; InsertText(r1, c1, keep.Text, out var er, out var ec); (Row, Col) = (er, Math.Max(0, ec - 1)); Done(); }
                    _inChange = false;
                    if (c == "p") Keep('"', Get(r1, c1, r2, c2, lines), lines, false);
                    return Need.Done;
                }
            case ":":
                Leave();
                Mode = Mode.Command;
                CommandKind = ':';
                CommandLine = "'<,'>";
                _lastVisual = (r1, r2);
                return Need.Done;
            case "I": case "A":
                {
                    Leave();
                    Remember();
                    (Row, Col) = (r1, c == "I" ? (lines ? FirstNonBlank(r1) : c1) : (lines ? Lines[r2].Length : c2 + 1));
                    if (c == "A" && !lines) Row = r1;
                    if (c == "A" && lines) Row = r2;
                    Mode = Mode.Insert;
                    return Need.Done;
                }
        }

        _lastVisual = (r1, r2);
        var m = Motion(k, ref i, n, "v");
        if (m.Need != Need.Done) return m.Need;
        if (m.TextObject)
        {
            if ((AnchorRow, AnchorCol) == (Row, Col) || true) (AnchorRow, AnchorCol) = (m.FromRow, m.FromCol);
            (Row, Col) = (m.Row, Math.Max(m.FromCol, m.Col));
            if (m.Lines && Mode == Mode.Visual) Mode = Mode.VisualLine;
            return Need.Done;
        }
        (Row, Col) = (m.Row, m.Col);
        if (c is not ("j" or "k" or "<Up>" or "<Down>")) _wantCol = c is "$" or "<End>" ? int.MaxValue : -1;
        return Need.Done;
    }

    private (int, int)? _lastVisual;

    /// <summary>The visual selection's two ends, first one first.</summary>
    public ((int Row, int Col) From, (int Row, int Col) To) Ordered()
    {
        var a = (AnchorRow, AnchorCol);
        var b = (Row, Col);
        return a.CompareTo(b) <= 0 ? (a, b) : (b, a);
    }

    // ── the command line ──

    private readonly List<string> _history = [];
    private int _historyAt = -1;

    private void CommandKey(string key)
    {
        switch (key)
        {
            case "<Esc>": case "<C-c>":
                Mode = Mode.Normal;
                CommandLine = "";
                return;
            case "<BS>": case "<C-h>":
                if (CommandLine.Length == 0) { Mode = Mode.Normal; return; }
                CommandLine = CommandLine[..^1];
                return;
            case "<Tab>": case "<S-Tab>":
                if (CommandKind == ':') CompleteCommandLine(key == "<S-Tab>");
                return;
            case "<C-u>": CommandLine = ""; return;
            case "<C-w>":
                var t = CommandLine.TrimEnd();
                var cut = t.Length;
                while (cut > 0 && !char.IsWhiteSpace(t[cut - 1])) cut--;
                CommandLine = t[..cut];
                return;
            case "<Up>": case "<Down>":
                if (_history.Count == 0) return;
                _historyAt = Math.Clamp((_historyAt < 0 ? _history.Count : _historyAt) + (key == "<Up>" ? -1 : 1), 0, _history.Count - 1);
                CommandLine = _history[_historyAt];
                return;
            case "<CR>": case "<C-j>": case "<C-m>":
                Mode = Mode.Normal;
                var line = CommandLine;
                CommandLine = "";
                _historyAt = -1;
                if (line.Length > 0 && CommandKind == ':') { _history.Remove(line); _history.Add(line); }
                if (CommandKind == ':') Ex(line);
                else Search(line, CommandKind == '?');
                return;
            case "<C-r>":   // (as in Vim, Ctrl+R then + puts the clipboard in)
                _pasteNext = true;
                return;
        }
        if (_pasteNext)
        {
            _pasteNext = false;
            var text = key switch { "+" or "*" => ClipboardGet(), "\"" => _regs.TryGetValue('"', out var r) ? r.Text : null, _ => key.Length == 1 && _regs.TryGetValue(key[0], out var r2) ? r2.Text : null };
            if (text is not null) CommandLine += text.Split('\n')[0];
            return;
        }
        if (KeyChar(key) is { } ch && ch != '\n') CommandLine += ch;
    }

    private bool _pasteNext;

    /// <summary>A ":" command, as typed after the colon.</summary>
    public void Ex(string cmd)
    {
        cmd = cmd.Trim().TrimStart(':').Trim();
        if (cmd.Length == 0) return;
        var i = 0;
        var range = Range(cmd, ref i, out var hasRange, out var bad);
        if (bad is not null) { Error(bad); return; }
        var rest = cmd[i..].TrimStart();
        if (rest.Length == 0)
        {
            if (hasRange) { Row = Math.Clamp(range.To, 0, Lines.Count - 1); Col = FirstNonBlank(Row); }
            return;
        }
        // the command's name: letters (and a ! after it)
        var nameEnd = 0;
        while (nameEnd < rest.Length && char.IsAsciiLetter(rest[nameEnd])) nameEnd++;
        if (nameEnd == 0) nameEnd = 1;
        var name = rest[..nameEnd];
        var bang = nameEnd < rest.Length && rest[nameEnd] == '!';
        var arg = rest[(nameEnd + (bang ? 1 : 0))..].Trim();
        // most commands work on the cursor's line unless given a range; :sort, :g and :w on the whole file
        var (r1, r2) = hasRange ? (range.From, range.To) : name is "sort" or "g" or "global" or "v" or "vglobal" or "w" or "write" ? (0, Lines.Count - 1) : (Row, Row);

        switch (name)
        {
            case "w": case "write":
                if (hasRange && !(r1 == 0 && r2 == Lines.Count - 1)) { Error("E140: writing part of a file isn't supported here"); return; }
                Write(arg.Length > 0 ? arg : null, bang);
                return;
            case "wq": case "x": case "xit": case "exit": case "wqa": case "wqall": case "xa": case "xall":
                if (name is "x" or "xit" or "exit" or "xa" or "xall" && !Dirty && arg.Length == 0 && (Path is null || File.Exists(Path))) { Quit = true; return; }
                if (Write(arg.Length > 0 ? arg : null, bang)) Quit = true;
                return;
            case "q": case "quit": case "qa": case "qall": case "quitall": case "close":
                if (Dirty && !bang) { Error("E37: No write since last change (add ! to override)"); return; }
                Quit = true;
                return;
            case "e": case "edit":
                if (arg.Length == 0)
                {
                    if (!bang && Dirty) { Error("E37: No write since last change (add ! to override)"); return; }
                    if (Path is not null) Open(Path);
                    return;
                }
                if (Dirty && !bang) { Error("E37: No write since last change (add ! to override)"); return; }
                Open(arg);
                return;
            case "Ex": case "Explore": case "Sex": case "Vex":
                if (Dirty && !bang) { Error("E37: No write since last change (add ! to override)"); return; }
                {
                    var from = IsFolder ? null : Path;
                    Open(arg.Length > 0 ? arg : Path is null ? Environment.CurrentDirectory : IsFolder ? Path : System.IO.Path.GetDirectoryName(Path)!);
                    if (from is not null && Lines.IndexOf(System.IO.Path.GetFileName(from)) is var at and >= 0) Row = at;
                }
                return;
            case "syntax": case "syn":
                Syntax_ = arg is not ("off" or "clear");
                return;
            case "cd":
                try { Environment.CurrentDirectory = arg.Length == 0 ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : System.IO.Path.GetFullPath(arg); Say(Environment.CurrentDirectory); }
                catch (Exception e) { Error("E344: " + e.Message); }
                return;
            case "sav": case "saveas":
                if (arg.Length == 0) { Error("E471: Argument required"); return; }
                Path = arg;
                Write(arg, bang);
                return;
            case "s": case "substitute": case "&": case "&&":
                Substitute(arg, r1, r2);
                return;
            case "g": case "global": case "v": case "vglobal":
                Global(arg, hasRange ? r1 : 0, hasRange ? r2 : Lines.Count - 1, name.StartsWith('v') || bang);
                return;
            case "d": case "delete":
                {
                    var reg = arg.Length > 0 && !char.IsDigit(arg[0]) ? arg[0] : '"';
                    Remember();
                    ApplyOp("d", reg, r1, 0, r2, Lines[r2].Length, true, []);
                    return;
                }
            case "y": case "yank":
                ApplyOp("y", arg.Length > 0 ? arg[0] : '"', r1, 0, r2, Lines[r2].Length, true, []);
                return;
            case "m": case "move": case "t": case "co": case "copy":
                {
                    var j = 0;
                    var dest = Range(arg, ref j, out var hasDest, out var badDest);
                    if (!hasDest || badDest is not null) { Error("E14: Invalid address"); return; }
                    var block = Lines.GetRange(r1, r2 - r1 + 1);
                    var to = dest.To;   // after this line (-1: at the top)
                    if (name is "m" or "move")
                    {
                        if (to >= r1 && to < r2) { Error("E134: Cannot move a range of lines into itself"); return; }
                        Remember();
                        Lines.RemoveRange(r1, block.Count);
                        if (to >= r2) to -= block.Count;
                    }
                    else Remember();
                    Lines.InsertRange(to + 1, block);
                    Row = to + block.Count;
                    Col = FirstNonBlank(Row);
                    Done();
                    return;
                }
            case "j": case "join":
                Remember();
                Row = r1;
                for (var t = 0; t < Math.Max(1, r2 - r1) && Row < Lines.Count - 1; t++) JoinBelow(!bang);
                Col = FirstNonBlank(Row);
                Done();
                return;
            case ">": case "<":
                ApplyOp(name, '"', r1, 0, r2, 0, true, []);
                return;
            case "u": case "undo": Undo(1); return;
            case "red": case "redo": Redo(1); return;
            case "noh": case "nohlsearch": ShowHighlight = false; return;
            case "set": case "se": Set(arg); return;
            case "h": case "help": Help(); return;
            case "pwd": Say(Environment.CurrentDirectory); return;
            case "f": case "file": Feed("<C-g>"); return;
            case "sort":
                {
                    Remember();
                    var part = Lines.GetRange(r1, r2 - r1 + 1);
                    var cmp = arg.Contains('i') ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                    if (arg.Contains('n')) part = [.. part.OrderBy(l => Regex.Match(l, "-?\\d+") is { Success: true } m && long.TryParse(m.Value, out var v) ? v : long.MinValue)];
                    else part.Sort(cmp);
                    if (arg.Contains('u')) part = [.. part.Distinct(cmp)];
                    if (bang) part.Reverse();
                    Lines.RemoveRange(r1, r2 - r1 + 1);
                    Lines.InsertRange(r1, part);
                    Done();
                    return;
                }
            case "norm": case "normal":
                {
                    var keys = Keys(arg);
                    for (var r = r1; r <= r2 && r < Lines.Count; r++)
                    {
                        (Row, Col, Mode) = (r, 0, Mode.Normal);
                        foreach (var key in keys) Feed(key);
                        if (Mode != Mode.Normal) Feed("<Esc>");
                    }
                    return;
                }
        }
        Error($"E492: Not an editor command: {cmd}");
    }

    /// <summary>Line ranges: N  .  $  %  'a  '&lt;,'&gt;  +N  -N  /pat/  and two of them with a comma (0-based here).</summary>
    private (int From, int To) Range(string s, ref int i, out bool any, out string? bad)
    {
        any = false;
        bad = null;
        while (i < s.Length && s[i] == ' ') i++;
        if (i < s.Length && s[i] == '%') { i++; any = true; return (0, Lines.Count - 1); }
        var a = Address(s, ref i, out var got, ref bad);
        if (!got) return (Row, Row);
        any = true;
        var b = a;
        if (i < s.Length && s[i] is ',' or ';')
        {
            i++;
            b = Address(s, ref i, out var got2, ref bad);
            if (!got2) b = Row;
        }
        if (bad is not null) return (Row, Row);
        if (a < -1 || b < -1 || a >= Lines.Count || b >= Lines.Count) { bad = "E16: Invalid range"; return (Row, Row); }
        if (b < a) (a, b) = (b, a);
        return (a, b);
    }

    private int Address(string s, ref int i, out bool got, ref string? bad)
    {
        got = false;
        var at = Row;
        if (i < s.Length)
        {
            if (char.IsDigit(s[i]))
            {
                var start = i;
                while (i < s.Length && char.IsDigit(s[i])) i++;
                at = int.Parse(s[start..i]) - 1;
                got = true;
            }
            else if (s[i] == '.') { i++; got = true; }
            else if (s[i] == '$') { i++; at = Lines.Count - 1; got = true; }
            else if (s[i] == '\'' && i + 1 < s.Length)
            {
                var mark = s[i + 1];
                i += 2;
                got = true;
                if (mark == '<' && _lastVisual is { } v) at = v.Item1;
                else if (mark == '>' && _lastVisual is { } v2) at = v2.Item2;
                else { bad = "E20: Mark not set"; return Row; }
            }
            else if (s[i] is '/' or '?')
            {
                var close = s.IndexOf(s[i], i + 1);
                var pat = close < 0 ? s[(i + 1)..] : s[(i + 1)..close];
                var back = s[i] == '?';
                i = close < 0 ? s.Length : close + 1;
                got = true;
                if (pat.Length > 0) LastSearch = pat;
                if (LastSearch is null || SearchFrom(LastSearch, Row, back ? 0 : Lines[Row].Length, back) is not { } hit) { bad = "E486: Pattern not found"; return Row; }
                at = hit.Item1;
            }
        }
        // +N / -N after it (or on their own: from the current line)
        while (i < s.Length && s[i] is '+' or '-')
        {
            var sign = s[i] == '+' ? 1 : -1;
            i++;
            var start = i;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            at += sign * (i > start ? int.Parse(s[start..i]) : 1);
            got = true;
        }
        return at;
    }

    private string? _lastSubPattern, _lastSubReplace, _lastSubFlags;

    /// <summary>:s/pattern/replacement/flags — flags g (every one on a line), i / I (case), c isn't asked here.</summary>
    private void Substitute(string arg, int r1, int r2)
    {
        string pat, rep, flags;
        if (arg.Length == 0 || char.IsLetterOrDigit(arg[0]) || arg[0] is ' ' or '"' or '|')
        {
            if (_lastSubPattern is null) { Error("E35: No previous regular expression"); return; }
            (pat, rep, flags) = (_lastSubPattern, _lastSubReplace ?? "", arg.Contains('&') ? _lastSubFlags ?? "" : arg);
        }
        else
        {
            var sep = arg[0];
            var parts = SplitUnescaped(arg[1..], sep);
            pat = parts.Count > 0 ? parts[0] : "";
            rep = parts.Count > 1 ? parts[1] : "";
            flags = parts.Count > 2 ? parts[2] : "";
            if (pat.Length == 0) pat = LastSearch ?? "";
            if (pat.Length == 0) { Error("E35: No previous regular expression"); return; }
        }
        _lastSubPattern = pat;
        _lastSubReplace = rep;
        _lastSubFlags = flags;
        LastSearch = pat;
        var re = Pattern(flags.Contains('i') ? "\\c" + pat : flags.Contains('I') ? "\\C" + pat : pat);
        if (re is null) { Error("E486: Bad pattern"); return; }
        var net = ReplacementToNet(rep);
        var all = flags.Contains('g');
        var changes = 0;
        var lines = 0;
        var last = -1;
        Remember();
        for (var r = r1; r <= r2; r++)
        {
            var before = Lines[r];
            var count = 0;
            string after;
            try
            {
                after = re.Replace(before, m => { count++; return m.Result(net); }, all ? -1 : 1);
            }
            catch (RegexMatchTimeoutException) { continue; }
            if (count == 0) continue;
            changes += count;
            lines++;
            // a \r in the replacement splits the line, as in Vim
            var split = after.Split('\r');
            Lines[r] = split[0];
            if (split.Length > 1)
            {
                Lines.InsertRange(r + 1, split[1..]);
                r += split.Length - 1;
                r2 += split.Length - 1;
            }
            last = r;
        }
        if (changes == 0)
        {
            _inChange = false;
            _undo.Pop();
            Error($"E486: Pattern not found: {pat}");
            return;
        }
        Row = last;
        Col = FirstNonBlank(last);
        Done();
        if (lines > 1 || changes > 2) Say($"{changes} substitution{(changes == 1 ? "" : "s")} on {lines} line{(lines == 1 ? "" : "s")}");
    }

    private static List<string> SplitUnescaped(string s, char sep)
    {
        var parts = new List<string>();
        var cur = new System.Text.StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == sep) { cur.Append(sep); i++; }
            else if (s[i] == sep) { parts.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(s[i]);
        }
        parts.Add(cur.ToString());
        return parts;
    }

    /// <summary>Vim's replacement text in .NET's: &amp; and \0 the match, \1–\9 groups, \n \r \t, \&amp; a real &amp;.</summary>
    private static string ReplacementToNet(string rep)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < rep.Length; i++)
        {
            var ch = rep[i];
            if (ch == '$') sb.Append("$$");
            else if (ch == '&') sb.Append("$0");
            else if (ch == '\\' && i + 1 < rep.Length)
            {
                var nx = rep[++i];
                if (char.IsDigit(nx)) sb.Append('$').Append(nx);
                else sb.Append(nx switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => nx });
            }
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>:g/pattern/command (and :v / :g! for lines that don't match) — d, s, normal, m0, t$, and so on.</summary>
    private void Global(string arg, int r1, int r2, bool invert)
    {
        if (arg.Length < 2) { Error("E476: Invalid command"); return; }
        var sep = arg[0];
        var parts = SplitUnescaped(arg[1..], sep);
        var pat = parts[0].Length > 0 ? parts[0] : LastSearch ?? "";
        var command = parts.Count > 1 ? string.Join(sep, parts.Skip(1)) : "p";
        if (command.Trim().Length == 0) command = "p";
        var re = Pattern(pat);
        if (re is null) { Error("E486: Bad pattern"); return; }
        LastSearch = pat;
        // the lines are marked first (as Vim does), then the command runs on each in turn; where a command adds or
        // removes lines, the marks below it move with them
        var marks = new List<int>();
        for (var r = r1; r <= r2; r++) if (re.IsMatch(Lines[r]) != invert) marks.Add(r);
        if (marks.Count == 0) { Error($"E486: Pattern not found: {pat}"); return; }
        var shown = new List<string>();
        Remember();
        var guard = 0;
        for (var m = 0; m < marks.Count && guard++ < 200000; m++)
        {
            if (marks[m] < 0 || marks[m] >= Lines.Count) continue;
            Row = marks[m];
            Col = 0;
            if (command.Trim() is "p" or "print") { shown.Add(Lines[Row]); continue; }
            var before = Lines.Count;
            Ex(command.Trim());
            _inChange = true;   // (all of it is one Undo step)
            var delta = Lines.Count - before;
            if (delta == 0) continue;
            for (var later = m + 1; later < marks.Count; later++)
                if (delta > 0 ? Row < marks[later] + delta : Row < marks[later]) marks[later] += delta;
        }
        _inChange = false;
        Dirty = true;
        if (shown.Count > 0) Say(string.Join("  |  ", shown.Take(20)));
    }

    private void Set(string arg)
    {
        string On(bool b) => b ? "" : "no";
        if (arg.Length == 0) { Say($"  {On(Number)}number  {On(RelativeNumber)}relativenumber  {On(CursorLine)}cursorline  {On(Syntax_)}syntax  {On(AutoPairs)}autopairs  {On(IndentGuides)}indentguides  {On(IgnoreCase)}ignorecase  {On(SmartCase)}smartcase  {On(ExpandTab)}expandtab  tabstop={TabStop}  shiftwidth={ShiftWidth}  scrolloff={ScrollOff}  colorcolumn={ColorColumn}  filetype={FileType}"); return; }
        foreach (var raw in arg.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var opt = raw;
            var value = (string?)null;
            if (opt.IndexOf('=') is var eq and > 0) { value = opt[(eq + 1)..]; opt = opt[..eq]; }
            var on = !opt.StartsWith("no");
            var flip = opt.EndsWith('!');
            var key = (on ? opt : opt[2..]).TrimEnd('!', '?');
            bool Flag(bool cur) => flip ? !cur : on;
            switch (key)
            {
                case "nu": case "number": Number = Flag(Number); break;
                case "rnu": case "relativenumber": RelativeNumber = Flag(RelativeNumber); break;
                case "ic": case "ignorecase": IgnoreCase = Flag(IgnoreCase); break;
                case "scs": case "smartcase": SmartCase = Flag(SmartCase); break;
                case "hls": case "hlsearch": HlSearch = Flag(HlSearch); break;
                case "et": case "expandtab": ExpandTab = Flag(ExpandTab); break;
                case "ts": case "tabstop" when int.TryParse(value, out var ts) && ts is > 0 and <= 32: TabStop = int.Parse(value!); break;
                case "sw": case "shiftwidth" when int.TryParse(value, out var sw) && sw is >= 0 and <= 32: ShiftWidth = int.Parse(value!) is 0 ? TabStop : int.Parse(value!); break;
                case "ff": case "fileformat":
                    if (value is "unix" or "dos" && _file is not null) { _file = new pxdNotepad.Data.TextFile { Path = _file.Path, Text = "", Encoding = _file.Encoding, Bom = _file.Bom, NewLine = value == "unix" ? "\n" : "\r\n", EndsWithNewLine = _file.EndsWithNewLine }; Dirty = true; }
                    else Say($"fileformat={(_file?.NewLine == "\n" ? "unix" : "dos")}");
                    break;
                case "cul": case "cursorline": CursorLine = Flag(CursorLine); break;
                case "syntax": case "syn": Syntax_ = Flag(Syntax_); break;
                case "ap": case "autopairs": AutoPairs = Flag(AutoPairs); break;
                case "ig": case "indentguides": IndentGuides = Flag(IndentGuides); break;
                case "list": ShowTrailing = Flag(ShowTrailing); break;
                case "mps": case "matchparen": MatchParen = Flag(MatchParen); break;
                case "yankflash": HighlightYank = Flag(HighlightYank); break;
                case "sleuth": Sleuth_ = Flag(Sleuth_); if (Sleuth_) Sleuth(); break;
                case "surround": Surround_ = Flag(Surround_); break;
                case "so": case "scrolloff" when int.TryParse(value, out var so) && so is >= 0 and <= 999: ScrollOff = int.Parse(value!); break;
                case "cc": case "colorcolumn": ColorColumn = int.TryParse(value?.TrimStart('+'), out var cc) && cc is > 0 and <= 999 ? cc : 0; break;
                case "wrap": case "ai": case "autoindent": case "ruler": case "showmode": case "termguicolors": case "mouse": case "si": case "smartindent": case "undofile": case "signcolumn": case "scl": break;   // accepted, nothing to do
                default: Error($"E518: Unknown option: {raw}"); return;
            }
        }
    }

    public static readonly string[] HelpLines =
    [
        "pxd: a Vim-style editor. Esc for normal mode, i to type, :w to save, :q to quit (:q! without saving, :wq both).",
        "Move: h j k l  w b e  0 ^ $  gg G  {count}G  f t ; ,  % { }  H M L  Ctrl+D/U/F/B  /text ?text n N * #",
        "Change: x dd dw d$ D cw cc C s S r R J ~ >> <<  p P  yy yw Y  u Ctrl+R .  iw aw i\" i( ip …  v V for visual",
        "Commands: :w [file] :e file (Tab completes) :s/a/b/g :%s/a/b/g :g/pat/d :sort :m :t :d :noh :set nu rnu cul ic et ts=4 sw=4 cc=80",
        "Extras: gcc gc{motion} comment  ys{motion}) yss\" ds( cs\"' surround  pairs ( [ { \" typed together  :Ex or pxd . lists a folder",
        "Your settings: ~/.pxdrc, one : command a line (set rnu, set cc=100, set noautopairs …)",
    ];

    private void Help() => Say(string.Join("   ", HelpLines));
}

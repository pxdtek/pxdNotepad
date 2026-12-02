using System.Text.RegularExpressions;

namespace pxdVim;

public sealed partial class Vim
{
    private struct Move
    {
        public Need Need;
        public int Row, Col;
        public bool Lines, Inclusive, TextObject, FirstNonBlank;
        public int FromRow, FromCol;
    }

    private static Move More => new() { Need = Need.More };
    private static Move Bad => new() { Need = Need.Bad };
    private Move To(int r, int c, bool inclusive = false, bool lines = false) => new() { Need = Need.Done, Row = r, Col = c, Inclusive = inclusive, Lines = lines };

    private (char Kind, char Ch)? _lastFind;

    /// <summary>
    /// Where a motion goes (for a plain move, an operator's other end, or visual mode). <paramref name="op"/> is the
    /// operator it's for (null: a move).
    /// </summary>
    private Move Motion(List<string> k, ref int j, int n, string? op)
    {
        var t = k[j];
        var given = HasCount(k, j);
        var line = Lines[Row];
        switch (t)
        {
            case "h": case "<Left>": case "<BS>": case "<C-h>":
                return To(Row, Math.Max(0, Col - n));
            case "l": case "<Right>": case "<Space>":
                return To(Row, Math.Min(op is null ? Math.Max(0, line.Length - 1) : line.Length, Col + n));
            case "j": case "<Down>": case "<C-n>": case "<C-j>":
                if (Row + n > Lines.Count - 1 && op is not null && Row == Lines.Count - 1) return Bad;
                return Vertical(Math.Min(Lines.Count - 1, Row + n));
            case "k": case "<Up>": case "<C-p>":
                if (Row == 0 && op is not null) return Bad;
                return Vertical(Math.Max(0, Row - n));
            case "+": case "<CR>": case "_" when n > 1:
                { var r = Math.Min(Lines.Count - 1, Row + (t == "_" ? n - 1 : n)); return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true, FirstNonBlank = true }; }
            case "_":
                return new Move { Need = Need.Done, Row = Row, Col = FirstNonBlank(Row), Lines = true, FirstNonBlank = true };
            case "-":
                { var r = Math.Max(0, Row - n); return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true, FirstNonBlank = true }; }
            case "0": case "<Home>": return To(Row, 0);
            case "^": return To(Row, FirstNonBlank(Row));
            case "$": case "<End>":
                {
                    var r = Math.Min(Lines.Count - 1, Row + n - 1);
                    return To(r, Math.Max(0, Lines[r].Length - 1), inclusive: true) with { Col = op is null ? Math.Max(0, Lines[r].Length - 1) : Lines[r].Length - 1 };
                }
            case "|": return To(Row, Math.Min(Math.Max(0, line.Length - 1), n - 1));
            case "w": case "W": case "e": case "E": case "b": case "B":
                {
                    var big = t is "W" or "E" or "B";
                    var (r, c) = (Row, Col);
                    // cw on a word changes just to its end (Vim's own exception)
                    if (op == "c" && t is "w" or "W" && c < line.Length && !char.IsWhiteSpace(line[c]))
                    {
                        for (var i = 0; i < n; i++) (r, c) = i == 0 && IsLastOfWord(r, c, big) ? (r, c) : WordEnd(r, c, big);
                        return To(r, c, inclusive: true);
                    }
                    for (var i = 0; i < n; i++)
                        (r, c) = t switch { "w" or "W" => WordStart(r, c, big), "e" or "E" => WordEnd(r, c, big), _ => WordBack(r, c, big) };
                    if (t is "e" or "E") return To(r, c, inclusive: true);
                    if (t is "w" or "W" && op is not null && r > Row && c <= Indent(Lines[r]).Length)
                    {
                        // dw on the last word of a line stops at the line's end, not at the next line's first word
                        r--;
                        c = Lines[r].Length;
                    }
                    if (t is "w" or "W" && op is null && r == Lines.Count - 1 && c >= Lines[r].Length) c = Math.Max(0, Lines[r].Length - 1);
                    return To(r, c);
                }
            case "G":
                { var r = given ? Math.Clamp(CountAt(k, j) - 1, 0, Lines.Count - 1) : Lines.Count - 1; return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true, FirstNonBlank = true }; }
            case "g":
                if (j + 1 >= k.Count) return More;
                j++;
                switch (k[j])
                {
                    case "g": { var r = given ? Math.Clamp(CountAt(k, j - 1) - 1, 0, Lines.Count - 1) : 0; return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true, FirstNonBlank = true }; }
                    case "e": case "E":
                        {
                            var (r, c) = (Row, Col);
                            for (var i = 0; i < n; i++) (r, c) = WordEndBack(r, c, k[j] == "E");
                            return To(r, c, inclusive: true);
                        }
                    case "_": { var r = Math.Min(Lines.Count - 1, Row + n - 1); var c = Lines[r].TrimEnd().Length - 1; return To(r, Math.Max(0, c), inclusive: true); }
                    case "0": return To(Row, 0);
                    case "$": return To(Row, Math.Max(0, line.Length - 1), inclusive: true);
                    case "j": return Vertical(Math.Min(Lines.Count - 1, Row + n));
                    case "k": return Vertical(Math.Max(0, Row - n));
                    default: return Bad;
                }
            case "f": case "F": case "t": case "T":
                {
                    if (j + 1 >= k.Count) return More;
                    j++;
                    if (KeyChar(k[j]) is not { } ch) return Bad;
                    _lastFind = (t[0], ch);
                    return Find(t[0], ch, n, false);
                }
            case ";": case ",":
                {
                    if (_lastFind is not { } f) return Bad;
                    var kind = t == ";" ? f.Kind : f.Kind switch { 'f' => 'F', 'F' => 'f', 't' => 'T', _ => 't' };
                    return Find(kind, f.Ch, n, true);
                }
            case "%":
                {
                    if (given) { var r = Math.Clamp((CountAt(k, j) * Lines.Count + 99) / 100 - 1, 0, Lines.Count - 1); return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true }; }
                    return Match() is { } m ? To(m.Row, m.Col, inclusive: true) : Bad;
                }
            case "}": case "{":
                {
                    var r = Row;
                    for (var i = 0; i < n; i++)
                    {
                        var step = t == "}" ? 1 : -1;
                        while (r + step >= 0 && r + step < Lines.Count && Lines[r].Trim().Length == 0) r += step;
                        while (r + step >= 0 && r + step < Lines.Count && Lines[r + step].Trim().Length > 0) r += step;
                        r = Math.Clamp(r + step, 0, Lines.Count - 1);
                    }
                    var end = t == "}" && r == Lines.Count - 1 && Lines[r].Trim().Length > 0;
                    return To(r, end ? Math.Max(0, Lines[r].Length - (op is null ? 1 : 0)) : 0);
                }
            case "H": { var r = Math.Min(Lines.Count - 1, Top + n - 1); return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true }; }
            case "L": { var r = Math.Max(0, Math.Min(Lines.Count - 1, Top + Height - 1) - (n - 1)); return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true }; }
            case "M": { var r = Math.Min(Lines.Count - 1, Top + (Math.Min(Height, Lines.Count - Top) - 1) / 2); return new Move { Need = Need.Done, Row = r, Col = FirstNonBlank(r), Lines = true }; }
            case "n": case "N":
                {
                    if (LastSearch is null) { Error("E35: No previous regular expression"); return Bad; }
                    var back = _searchBack ^ (t == "N");
                    (int, int)? at = (Row, Col);
                    for (var i = 0; i < n && at is { } p; i++) at = SearchFrom(LastSearch, p.Item1, p.Item2, back);
                    if (at is not { } hit) { Error($"E486: Pattern not found: {LastSearch}"); return Bad; }
                    ShowSearch(back);
                    return To(hit.Item1, hit.Item2);
                }
            case "*": case "#":
                {
                    var (s, _, _) = WordUnder();
                    if (s.Length == 0) { Error("E348: No string under cursor"); return Bad; }
                    LastSearch = (char.IsLetterOrDigit(s[0]) || s[0] == '_' ? "\\b" : "") + Regex.Escape(s) + (char.IsLetterOrDigit(s[^1]) || s[^1] == '_' ? "\\b" : "");
                    _searchBack = t == "#";
                    (int, int)? at = (Row, Col);
                    for (var i = 0; i < n && at is { } p; i++) at = SearchFrom(LastSearch, p.Item1, p.Item2, _searchBack);
                    if (at is not { } hit) return Bad;
                    ShowSearch(_searchBack);
                    return To(hit.Item1, hit.Item2);
                }
            case "i": case "a":
                {
                    if (op is null && Mode == Mode.Normal) return Bad;
                    if (j + 1 >= k.Count) return More;
                    j++;
                    return TextObject(t == "a", k[j], n);
                }
        }
        return Bad;
    }

    private static bool HasCount(List<string> k, int j) => j > 0 && k[j - 1].Length == 1 && char.IsDigit(k[j - 1][0]);

    /// <summary>The count right before key j (all of it: "12G").</summary>
    private static int CountAt(List<string> k, int j)
    {
        var start = j;
        while (start > 0 && k[start - 1].Length == 1 && char.IsDigit(k[start - 1][0])) start--;
        var s = string.Concat(k.GetRange(start, j - start)).TrimStart('0');
        // an operator's count and the motion's multiply ("2d3G" isn't a thing; take the motion's)
        return int.TryParse(s, out var v) ? v : 0;
    }

    private Move Vertical(int r)
    {
        if (_wantCol < 0) _wantCol = ScreenCol(Row, Col);
        var line = Lines[r];
        var c = 0;
        if (_wantCol == int.MaxValue) c = Math.Max(0, line.Length - 1);
        else
            while (c < line.Length - 1 && ScreenCol(r, c + 1) <= _wantCol) c++;
        return new Move { Need = Need.Done, Row = r, Col = c, Lines = true };
    }

    private Move Find(char kind, char ch, int n, bool repeat)
    {
        var line = Lines[Row];
        var c = Col;
        for (var i = 0; i < n; i++)
        {
            if (kind is 'f' or 't')
            {
                var from = c + 1 + (kind == 't' && repeat && i == 0 && c + 1 < line.Length && line[c + 1] == ch ? 1 : 0);
                var at = from < line.Length ? line.IndexOf(ch, from) : -1;
                if (at < 0) return Bad;
                c = at;
            }
            else
            {
                var from = c - 1 - (kind == 'T' && repeat && i == 0 && c - 1 >= 0 && line[c - 1] == ch ? 1 : 0);
                var at = from >= 0 ? line.LastIndexOf(ch, from) : -1;
                if (at < 0) return Bad;
                c = at;
            }
        }
        return kind switch
        {
            'f' => To(Row, c, inclusive: true),
            't' => To(Row, c - 1, inclusive: true),
            'F' => To(Row, c),
            _ => To(Row, c + 1),
        };
    }

    private (int Row, int Col)? Match()
    {
        var line = Lines[Row];
        var c = Col;
        while (c < line.Length && "()[]{}".IndexOf(line[c]) < 0) c++;
        if (c >= line.Length) return null;
        var open = line[c];
        var pairs = "()[]{}";
        var idx = pairs.IndexOf(open);
        var forward = idx % 2 == 0;
        var close = pairs[forward ? idx + 1 : idx - 1];
        var depth = 0;
        var (r, cc) = (Row, c);
        while (true)
        {
            var ch = Lines[r].Length > cc && cc >= 0 ? Lines[r][cc] : '\0';
            if (ch == open) depth++;
            else if (ch == close && --depth == 0) return (r, cc);
            if (forward)
            {
                if (++cc >= Lines[r].Length) { if (++r >= Lines.Count) return null; cc = -1; while (Lines[r].Length == 0) { if (++r >= Lines.Count) return null; } cc = 0; continue; }
            }
            else
            {
                if (--cc < 0) { if (--r < 0) return null; cc = Lines[r].Length - 1; }
            }
        }
    }

    // ── words ──

    private static int Class(char ch, bool big) => char.IsWhiteSpace(ch) ? 0 : big || char.IsLetterOrDigit(ch) || ch == '_' ? 1 : 2;

    private bool IsLastOfWord(int r, int c, bool big)
    {
        var line = Lines[r];
        return c + 1 >= line.Length || Class(line[c + 1], big) != Class(line[c], big);
    }

    private (int, int) WordStart(int r, int c, bool big)
    {
        var line = Lines[r];
        if (c < line.Length)
        {
            var cls = Class(line[c], big);
            if (cls != 0) while (c < line.Length && Class(line[c], big) == cls) c++;
        }
        while (true)
        {
            while (c < line.Length && Class(line[c], big) == 0) c++;
            if (c < line.Length) return (r, c);
            if (r == Lines.Count - 1) return (r, line.Length);
            r++;
            c = 0;
            line = Lines[r];
            if (line.Length == 0) return (r, 0);
        }
    }

    private (int, int) WordEnd(int r, int c, bool big)
    {
        // one on, past any space (and line ends), then to the end of that word
        if (!Step(ref r, ref c)) return (r, c);
        while (Lines[r].Length == 0 || Class(Lines[r][c], big) == 0)
            if (!Step(ref r, ref c)) return (r, c);
        var cls = Class(Lines[r][c], big);
        while (c + 1 < Lines[r].Length && Class(Lines[r][c + 1], big) == cls) c++;
        return (r, c);
    }

    private (int, int) WordBack(int r, int c, bool big)
    {
        if (!StepBack(ref r, ref c)) return (r, c);
        while (Lines[r].Length > 0 && Class(Lines[r][c], big) == 0)
            if (!StepBack(ref r, ref c)) return (r, c);
        if (Lines[r].Length == 0) return (r, 0);
        var cls = Class(Lines[r][c], big);
        while (c > 0 && Class(Lines[r][c - 1], big) == cls) c--;
        return (r, c);
    }

    private (int, int) WordEndBack(int r, int c, bool big)
    {
        var line = Lines[r];
        if (line.Length > 0 && c < line.Length)
        {
            var cls = Class(line[c], big);
            while (c > 0 && Class(line[c], big) == cls) { if (Class(line[c - 1], big) != cls) { c--; break; } c--; }
            if (c == 0 && Class(line[0], big) == cls) { if (!StepBack(ref r, ref c)) return (r, c); }
        }
        while (Lines[r].Length > 0 && Class(Lines[r][c], big) == 0)
            if (!StepBack(ref r, ref c)) return (r, c);
        return (r, c);
    }

    /// <summary>One character on (onto the next line when at the end of one; an empty line is a stop).</summary>
    private bool Step(ref int r, ref int c)
    {
        if (c + 1 < Lines[r].Length) { c++; return true; }
        if (r + 1 >= Lines.Count) return false;
        r++;
        c = 0;
        return true;
    }

    private bool StepBack(ref int r, ref int c)
    {
        if (c > 0) { c--; return true; }
        if (r == 0) return false;
        r--;
        c = Math.Max(0, Lines[r].Length - 1);
        return true;
    }

    private (string Word, int From, int To) WordUnder()
    {
        var line = Lines[Row];
        if (line.Length == 0) return ("", 0, 0);
        var c = Math.Min(Col, line.Length - 1);
        while (c < line.Length && Class(line[c], false) != 1) c++;
        if (c >= line.Length) return ("", 0, 0);
        int a = c, b = c;
        while (a > 0 && Class(line[a - 1], false) == 1) a--;
        while (b + 1 < line.Length && Class(line[b + 1], false) == 1) b++;
        return (line[a..(b + 1)], a, b);
    }

    // ── text objects ──

    private Move TextObject(bool around, string what, int n)
    {
        var line = Lines[Row];
        switch (what)
        {
            case "w": case "W":
                {
                    if (line.Length == 0) return Bad;
                    var big = what == "W";
                    var c = Math.Min(Col, line.Length - 1);
                    var cls = Class(line[c], big);
                    int a = c, b = c;
                    while (a > 0 && Class(line[a - 1], big) == cls) a--;
                    while (b + 1 < line.Length && Class(line[b + 1], big) == cls) b++;
                    for (var i = 1; i < n && b + 1 < line.Length; i++)
                    {
                        var next = Class(line[b + 1], big);
                        b++;
                        while (b + 1 < line.Length && Class(line[b + 1], big) == next) b++;
                    }
                    if (around)
                    {
                        if (b + 1 < line.Length && Class(line[b + 1], big) == 0 && cls != 0) { while (b + 1 < line.Length && Class(line[b + 1], big) == 0) b++; }
                        else if (cls != 0) while (a > 0 && Class(line[a - 1], big) == 0) a--;
                    }
                    return Obj(Row, a, Row, b);
                }
            case "\"": case "'": case "`":
                {
                    var q = what[0];
                    var marks = new List<int>();
                    for (var i = 0; i < line.Length; i++) if (line[i] == q && (i == 0 || line[i - 1] != '\\')) marks.Add(i);
                    for (var p = 0; p + 1 < marks.Count; p += 2)
                    {
                        if (Col > marks[p + 1] && p + 2 < marks.Count) continue;
                        if (Col > marks[p + 1]) return Bad;
                        var (a, b) = (marks[p], marks[p + 1]);
                        if (!around) return b - a <= 1 ? Obj(Row, a + 1, Row, a, empty: true) : Obj(Row, a + 1, Row, b - 1);
                        var e = b;
                        while (e + 1 < line.Length && line[e + 1] == ' ') e++;
                        return Obj(Row, a, Row, e);
                    }
                    return Bad;
                }
            case "(": case ")": case "b": case "[": case "]": case "{": case "}": case "B": case "<": case ">":
                {
                    var (open, close) = what switch { "(" or ")" or "b" => ('(', ')'), "[" or "]" => ('[', ']'), "{" or "}" or "B" => ('{', '}'), _ => ('<', '>') };
                    var start = Enclosing(open, close, n);
                    if (start is not { } s) return Bad;
                    var end = Closing(s.Row, s.Col, open, close);
                    if (end is not { } e) return Bad;
                    if (around) return Obj(s.Row, s.Col, e.Row, e.Col);
                    // the brackets on lines of their own: what's inside is the lines between them
                    if (e.Row > s.Row && s.Col == Lines[s.Row].Length - 1 && Lines[e.Row][..e.Col].Trim().Length == 0)
                    {
                        if (e.Row - s.Row < 2) return Obj(e.Row, 0, e.Row, -1, empty: true);
                        return new Move { Need = Need.Done, TextObject = true, FromRow = s.Row + 1, FromCol = 0, Row = e.Row - 1, Col = Lines[e.Row - 1].Length, Lines = true };
                    }
                    var (r1, c1) = (s.Row, s.Col + 1);
                    var (r2, c2) = (e.Row, e.Col - 1);
                    if ((r2, c2).CompareTo((r1, c1)) < 0) return Obj(r1, c1, r1, c1 - 1, empty: true);
                    return Obj(r1, c1, r2, c2);
                }
            case "p":
                {
                    var blank = line.Trim().Length == 0;
                    int a = Row, b = Row;
                    while (a > 0 && (Lines[a - 1].Trim().Length == 0) == blank) a--;
                    while (b + 1 < Lines.Count && (Lines[b + 1].Trim().Length == 0) == blank) b++;
                    if (around) while (b + 1 < Lines.Count && Lines[b + 1].Trim().Length == 0) b++;
                    return new Move { Need = Need.Done, TextObject = true, FromRow = a, FromCol = 0, Row = b, Col = Lines[b].Length, Lines = true };
                }
        }
        return Bad;
    }

    private static Move Obj(int r1, int c1, int r2, int c2, bool empty = false) =>
        new() { Need = Need.Done, TextObject = true, FromRow = r1, FromCol = c1, Row = r2, Col = c2, Inclusive = !empty };

    /// <summary>The n-th unmatched opening bracket before (or at) the cursor.</summary>
    private (int Row, int Col)? Enclosing(char open, char close, int n)
    {
        var (r, c) = (Row, Col);
        var depth = 0;
        if (c < Lines[r].Length && Lines[r][c] == open) { if (--n == 0) return (r, c); }
        else if (c < Lines[r].Length && Lines[r][c] == close) depth++;
        while (true)
        {
            if (c > 0) c--;
            else { if (r == 0) return null; r--; c = Lines[r].Length; if (c == 0) continue; c--; }
            if (c >= Lines[r].Length) continue;
            var ch = Lines[r][c];
            if (ch == close) depth++;
            else if (ch == open)
            {
                if (depth > 0) depth--;
                else if (--n == 0) return (r, c);
            }
        }
    }

    private (int Row, int Col)? Closing(int r, int c, char open, char close)
    {
        var depth = 0;
        while (r < Lines.Count)
        {
            for (; c < Lines[r].Length; c++)
            {
                if (Lines[r][c] == open) depth++;
                else if (Lines[r][c] == close && --depth == 0) return (r, c);
            }
            r++;
            c = 0;
        }
        return null;
    }

    // ── search ──

    private Regex? Pattern(string pat)
    {
        var opts = RegexOptions.CultureInvariant;
        if (IgnoreCase && !(SmartCase && pat.Any(char.IsUpper))) opts |= RegexOptions.IgnoreCase;
        // \c and \C in the pattern, as in Vim
        if (pat.Contains("\\c")) { opts |= RegexOptions.IgnoreCase; pat = pat.Replace("\\c", ""); }
        if (pat.Contains("\\C")) { opts &= ~RegexOptions.IgnoreCase; pat = pat.Replace("\\C", ""); }
        pat = VimToNet(pat);
        try { return new Regex(pat, opts, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException)
        {
            try { return new Regex(Regex.Escape(pat), opts, TimeSpan.FromSeconds(1)); }
            catch { return null; }
        }
    }

    /// <summary>The bits of Vim's pattern language that differ from .NET's: \&lt; \&gt; word edges, \( \) \| groups.</summary>
    private static string VimToNet(string p) =>
        p.Replace("\\<", "\\b").Replace("\\>", "\\b").Replace("\\(", "(").Replace("\\)", ")").Replace("\\|", "|").Replace("\\{", "{").Replace("\\+", "+").Replace("\\=", "?");

    /// <summary>The next match after (or before) a place, going round the end of the file. Null: none anywhere.</summary>
    private (int, int)? SearchFrom(string pat, int r, int c, bool back)
    {
        var re = Pattern(pat);
        if (re is null) return null;
        var total = Lines.Count;
        for (var i = 0; i <= total; i++)
        {
            var row = back ? ((r - i) % total + total) % total : (r + i) % total;
            var line = Lines[row];
            try
            {
                if (!back)
                {
                    var from = i == 0 ? c + 1 : 0;
                    if (from > line.Length) continue;
                    var m = re.Match(line, from);
                    if (m.Success) return (row, m.Index);
                    if (i == total && r == row) break;
                }
                else
                {
                    var limit = i == 0 ? c : int.MaxValue;
                    var best = -1;
                    for (var m = re.Match(line); m.Success; m = m.NextMatch())
                    {
                        if (m.Index >= limit) break;
                        best = m.Index;
                        if (m.Length == 0 && m.Index >= line.Length) break;
                    }
                    if (best >= 0) return (row, best);
                }
            }
            catch (RegexMatchTimeoutException) { return null; }
        }
        return null;
    }

    private void ShowSearch(bool back) => Say((back ? "?" : "/") + LastSearch);

    /// <summary>Where the last search's matches are on a line (for highlighting).</summary>
    public IEnumerable<(int From, int Length)> Matches(int row)
    {
        if (!HlSearch || !ShowHighlight || LastSearch is null) yield break;
        var re = Pattern(LastSearch);
        if (re is null) yield break;
        MatchCollection ms;
        try { ms = re.Matches(Lines[row]); _ = ms.Count; }
        catch (RegexMatchTimeoutException) { yield break; }
        foreach (Match m in ms) if (m.Length > 0) yield return (m.Index, m.Length);
    }

    private void Search(string pat, bool back)
    {
        if (pat.Length == 0)
        {
            if (LastSearch is null) { Error("E35: No previous regular expression"); return; }
            pat = LastSearch;
        }
        LastSearch = pat;
        _searchBack = back;
        ShowHighlight = true;
        if (SearchFrom(pat, Row, Col, back) is { } hit)
        {
            (Row, Col) = hit;
            ShowSearch(back);
        }
        else Error($"E486: Pattern not found: {pat}");
    }
}

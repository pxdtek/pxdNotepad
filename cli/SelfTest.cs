namespace pxdVim;

/// <summary>pxd --self-test: Vim key sequences against what Vim gives.</summary>
public static class SelfTest
{
    private static int _pass, _fail;

    private static void Ok(bool cond, string what)
    {
        if (cond) _pass++;
        else { _fail++; Console.WriteLine("FAIL " + what); }
    }

    /// <summary>Text (lines with \n, the cursor at the |), keys, and what should come out (the cursor at the |).</summary>
    private static Vim T(string start, string keys, string want, string? note = null)
    {
        var v = new Vim { Height = 20, Width = 80 };
        var at = start.IndexOf('|');
        var text = start.Replace("|", "");
        v.Lines = [.. text.Split('\n')];
        if (at >= 0)
        {
            var before = start[..at];
            v.Row = before.Count(ch => ch == '\n');
            v.Col = before.Length - (before.LastIndexOf('\n') + 1);
        }
        v.FeedAll(keys);
        var got = v.Text;
        var cursor = want.IndexOf('|');
        var wantText = want.Replace("|", "");
        string Show(string s) => s.Replace("\n", "⏎");
        if (cursor >= 0)
        {
            var before = want[..cursor];
            var (r, c) = (before.Count(ch => ch == '\n'), before.Length - (before.LastIndexOf('\n') + 1));
            Ok(got == wantText && v.Row == r && v.Col == c, $"{note ?? keys}: \"{Show(start)}\" → \"{Show(got)}\" at {v.Row},{v.Col} (wanted \"{Show(want)}\")");
        }
        else Ok(got == wantText, $"{note ?? keys}: \"{Show(start)}\" → \"{Show(got)}\" (wanted \"{Show(wantText)}\")");
        return v;
    }

    public static int Run()
    {
        // moving
        T("|one two three", "w", "one |two three");
        T("|one two three", "2w", "one two |three");
        T("|one two three", "e", "on|e two three");
        T("one two |three", "b", "one |two three");
        T("one two thre|e", "0", "|one two three");
        T("  |one", "0^", "  |one");
        T("|one two", "$", "one tw|o");
        T("|foo.bar(baz)", "w", "foo|.bar(baz)");
        T("|foo.bar(baz)", "W", "foo.bar(baz|)", "W past the last WORD goes to the end");
        T("|foo.bar baz", "W", "foo.bar |baz");
        T("one\n|two\nthree", "j", "one\ntwo\n|three");
        T("one\n|two\nthree", "k", "|one\ntwo\nthree");
        T("|a\nb\nc\nd", "G", "a\nb\nc\n|d");
        T("a\nb\nc\n|d", "gg", "|a\nb\nc\nd");
        T("|a\nb\nc\nd", "3G", "a\nb\n|c\nd");
        T("|a\nb\nc\nd", ":3<CR>", "a\nb\n|c\nd");
        T("|abcdef", "fd", "abc|def");
        T("|abcdef", "td", "ab|cdef");
        T("abcde|f", "Fb", "a|bcdef");
        T("|a,b,c,d", "f,;", "a,b|,c,d");
        T("|a,b,c,d", "f,;,", "a|,b,c,d");
        T("|if (a(b)) x", "%", "if (a(b)|) x");
        T("|para one\nstill\n\npara two", "}", "para one\nstill\n|\npara two");
        T("longer line here\n|x\nlonger line here", "$kj", "longer line here\n|x\nlonger line here");
        T("abcdefgh\n|x\nabcdefgh", "kl", "a|bcdefgh\nx\nabcdefgh");
        T("ab|cdefgh\nx\nabcdefgh", "jj", "abcdefgh\nx\nab|cdefgh", "j keeps the column across a short line");
        T("one\n\n|three", "b", "one\n|\nthree", "b stops on an empty line");
        T("|one\n\nthree", "w", "one\n|\nthree", "w stops on an empty line");

        // deleting, changing
        T("one |two three", "dw", "one |three");
        T("one two |three", "dw", "one two| ");
        T("one |two\nthree", "dw", "one| \nthree", "dw on a line's last word stops at its end");
        T("one |two three", "d2w", "one| ");
        T("one |two three", "2dw", "one| ");
        T("one |two three", "de", "one | three");
        T("one two |three", "db", "one |three");
        T("one |two three", "d$", "one| ");
        T("one |two three", "D", "one| ");
        T("|one two", "x", "|ne two");
        T("|one two", "3x", "| two");
        T("on|e", "X", "o|e");
        T("a\n|b\nc", "dd", "a\n|c");
        T("a\nb\n|c", "dd", "a\n|b", "dd on the last line goes up");
        T("|a\nb\nc\nd", "2dd", "|c\nd");
        T("|a\nb\nc\nd", "dj", "|c\nd");
        T("a\nb\n|c\nd", "dk", "a\n|d");
        T("a\n|b\nc\nd", "dG", "|a");
        T("a\nb\n|c\nd", "dgg", "|d");
        T("|abcdef", "dfd", "|ef");
        T("|abcdef", "dtd", "|def");
        T("one |two three", "cwX<Esc>", "one |X three");
        T("one t|wo three", "cwX<Esc>", "one t|X three");
        T("one |two three", "ceX<Esc>", "one |X three");
        T("one |two three", "ciwX<Esc>", "one |X three");
        T("one |two three", "daw", "one |three");
        T("say \"he|llo there\" ok", "ci\"x<Esc>", "say \"|x\" ok");
        T("say \"he|llo there\" ok", "da\"", "say |ok");
        T("f(a, |b, c)", "ci(x<Esc>", "f(|x)");
        T("f(a, |b, c)", "da(", "|f");
        T("f(a, (|b), c)", "di(", "f(a, (|), c)");
        T("f(a, (|b), c)", "d2i(", "f(|)");
        T("{\n  |x\n}", "di{", "{\n|}");
        T("one |two", "C!<Esc>", "one |!");
        T("  |one two", "cc!<Esc>", "  |!");
        T("|abc", "sX<Esc>", "|Xbc");
        T("|abc", "SX<Esc>", "|X");
        T("|abc", "rx", "|xbc");
        T("|abc", "3rx", "xx|x");
        T("|abc", "~~", "AB|c");
        T("|hello world", "gUiw", "|HELLO world");
        T("|HELLO", "guu", "|hello");
        T("|Hello", "g~~", "|hELLO");
        T("|one\ntwo", "J", "one| two");
        T("|one\n   two", "J", "one| two");
        T("|a\nb\nc", "3J", "a b| c");
        T("|a", ">>", "\t|a");
        T("\t|a", "<<", "|a");
        T("|a\nb", ">j", "\t|a\n\tb");
        T("ab|c", "Rxy<Esc>", "abx|y");
        T("ab|cd", "Rxy<BS><BS><Esc>", "a|bcd");

        // yank and put
        T("|one two", "yiwP", "on|eone two");
        T("|one two", "yiw$p", "one twoon|e");
        T("|a\nb", "yyp", "a\n|a\nb");
        T("|a\nb", "yyP", "|a\na\nb");
        T("|a\nb", "Yjp", "a\nb\n|a");
        T("|a\nb", "ddp", "b\n|a");
        T("|one two", "dwP", "one| two");
        T("|abc", "xp", "b|ac");
        T("|a\nb", "\"ayy\"byyj\"ap", "a\nb\n|a");
        T("|a\nb\nc", "\"ayyj\"Ayyj\"ap", "a\nb\nc\n|a\nb");
        T("|one", "3yyp", "one\n|one", "3yy on one line");
        T("|x", "yl3p", "xxx|x");

        // insert
        T("|abc", "iX<Esc>", "|Xabc");
        T("|abc", "aX<Esc>", "a|Xbc");
        T("  |abc", "IX<Esc>", "  |Xabc");
        T("|abc", "AX<Esc>", "abc|X");
        T("  |abc", "oX<Esc>", "  abc\n  |X");
        T("  |abc", "OX<Esc>", "  |X\n  abc");
        T("ab|c", "i<CR><Esc>", "ab\n|c");
        T("  ab|c", "i<CR>x<Esc>", "  ab\n  |xc");
        T("ab|c", "i<BS><BS><Esc>", "|c");
        T("a\n|b", "i<BS><Esc>", "|ab");
        T("one two|", "a<C-w><Esc>", "one| ");
        T("|abc", "3ix<Esc>", "xx|xabc");
        T("|", "3Aab<Esc>", "ababa|b");
        T("|ab", "i<Tab><Esc>", "|\tab");

        // undo, redo, repeat
        T("|one two three", "dwu", "|one two three");
        T("|one two three", "dwdwuu", "|one two three");
        T("|one two three", "dwu<C-r>", "|two three");
        T("|abc", "iXY<Esc>u", "|abc");
        T("|a b c d", "dw.", "|c d");
        T("|a b c d", "dw2.", "|d");
        T("|abc\nabc", "AX<Esc>j.", "abcX\nabc|X");
        T("|abc\nabc", "ciwX<Esc>j.", "X\n|X");
        T("|a\nb\nc", "dd.", "|c");
        T("|one\ntwo", "xj.", "ne\n|wo");
        T("|ab", "~.", "A|B");

        // visual
        T("|one two three", "vey", "|one two three");
        T("|one two three", "ved", "| two three");
        T("|one two three", "vwd", "|wo three");
        T("one |two three", "viwd", "one | three");
        T("a\n|b\nc", "Vd", "a\n|c");
        T("|a\nb\nc", "Vjd", "|c");
        T("|a\nb\nc", "Vj>", "\t|a\n\tb\nc");
        T("|abc", "vlU", "|ABc");
        T("|abc", "vlrx", "|xxc");
        T("|ab\ncd", "VjJ", "ab| cd");
        T("one |two", "viwy$p", "one twotw|o");
        T("|one two", "yiwwviwp", "one on|e");
        T("|a\nb", "yyjVp", "a\n|a");
        T("|abc", "vlc!<Esc>", "|!c");
        T("|ab", "vo<Esc>", "|ab");

        // search
        T("|one two one", "/one<CR>", "one two |one");
        T("one two |one", "?two<CR>", "one |two one");
        T("|a x a x a", "/x<CR>n", "a x a |x a");
        T("|a x a x a", "/x<CR>nN", "a |x a x a");
        T("a x a x |a", "/x<CR>", "a |x a x a", "search goes round the end");
        T("|word other word", "*", "word other |word");
        T("|ab\nab", "/b<CR>dn", "a|b", "d with a search (exclusive)");

        // : commands
        T("|a a\na a", ":s/a/b/<CR>", "|b a\na a");
        T("|a a\na a", ":s/a/b/g<CR>", "|b b\na a");
        T("|a a\na a", ":%s/a/b/g<CR>", "b b\n|b b");
        T("|foo bar", ":s/\\(foo\\) \\(bar\\)/\\2 \\1/<CR>", "|bar foo");
        T("|foo", ":s/o/&&/g<CR>", "|foooo");
        T("|a,b", ":s/,/\\r/<CR>", "a\n|b");
        T("|Foo", ":s/foo/x/i<CR>", "|x");
        T("|a\nb\nc\nd", ":2,3d<CR>", "a\n|d");
        T("|keep\ndrop x\nkeep\ndrop y", ":g/drop/d<CR>", "keep\n|keep");
        T("|keep\ndrop x\nkeep", ":v/keep/d<CR>", "keep\n|keep");
        T("|a\nb\nc", ":g/^/m0<CR>", "|c\nb\na");
        T("|c\na\nb", ":sort<CR>", "|a\nb\nc");
        T("|a\nb\nc", ":1m$<CR>", "b\nc\n|a");
        T("|a\nb", ":t.<CR>", "a\n|a\nb");
        T("|a\nb\nc", ":2,3j<CR>", "a\n|b c");
        T("|x", ":set nu<CR>", "|x");
        T("|x a", ":norm Ay<CR>", "x a|y");
        T("|ab\ncd", ":%norm Ax<CR>", "abx\ncd|x");
        T("|a\nb\nc", "Vj:s/$/!/<CR>", "a!\n|b!\nc");
        T("|x", ":nonsense<CR>", "|x");

        // the screen
        {
            var v = new Vim { Height = 3, Width = 40 };
            v.Lines = ["one", "two"];
            var s = Screen.Render(v, 40, 5, color: false).Split('\n');
            Ok(s[0] == "one" && s[1] == "two" && s[2] == "~" && s[3].StartsWith(" NORMAL  [No Name]") && s[3].Contains("1,1"), $"the screen: text, ~ past the end, status line ({string.Join(" / ", s)})");
            v.FeedAll(":set nu<CR>");
            s = Screen.Render(v, 40, 5, color: false).Split('\n');
            Ok(s[0] == "  1 one", $"line numbers ({s[0]})");
            v.FeedAll("A!<Esc>");
            Ok(Screen.Render(v, 40, 5, color: false).Contains("[+]"), "[+] once changed");
            var colored = Screen.Render(v, 40, 5, color: true);
            Ok(colored.Contains("\x1b[1;8H"), "the cursor goes to its place (after the line number)");
            v.Lines = [new string('x', 50)];
            v.Row = 0; v.Col = 45; v.Clamp();
            Ok(v.Left > 0, $"a long line scrolls sideways ({v.Left})");
            v.Lines = [.. Enumerable.Range(1, 100).Select(i => "line " + i)];
            v.FeedAll("G");
            Ok(v.Top == 97 && Screen.Render(v, 40, 5, color: false).Contains("Bot"), $"the view follows the cursor ({v.Top})");
        }

        // files: a new one is made on :w, line endings and encoding are kept
        {
            var dir = Path.Combine(Path.GetTempPath(), "pxd-test-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "note.txt");
                var v = new Vim();
                v.Open(path);
                Ok(v.Message.Contains("[New]") && !File.Exists(path), "a file that isn't there opens empty ([New]), and isn't made yet");
                v.FeedAll("ihello<CR>world<Esc>:wq<CR>");
                Ok(v.Quit && File.ReadAllText(path) == "hello\r\nworld\r\n", $":wq makes it, with Windows line endings ({File.ReadAllText(path).Replace("\r", "\\r").Replace("\n", "\\n")})");
                File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\n', (byte)'b']);
                v = new Vim();
                v.Open(path);
                v.FeedAll("ggAx<Esc>:w<CR>");
                var bytes = File.ReadAllBytes(path);
                Ok(bytes.SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'x', (byte)'\n', (byte)'b' }), "a file's BOM, \\n endings and no last line break are kept");
                v.FeedAll("Ay<Esc>:q<CR>");
                Ok(!v.Quit && v.MessageIsError && v.Message.StartsWith("E37"), "q with changes: E37");
                v.FeedAll(":q!<CR>");
                Ok(v.Quit, "q! quits anyway");
                v = new Vim();
                v.Open(path);
                v.FeedAll("ZZ");
                Ok(v.Quit, "ZZ with nothing changed just quits");
                v = new Vim();
                v.Open(Path.Combine(dir, "sub", "x.txt"));
                v.FeedAll("ia<Esc>:w<CR>");
                Ok(v.MessageIsError && v.Message.Contains("E212"), "no such folder: says so");
                v.FeedAll($":w {Path.Combine(dir, "other.txt")}<CR>");
                Ok(File.Exists(Path.Combine(dir, "other.txt")), ":w name writes a copy");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { /* left */ }
            }
        }

        Console.WriteLine($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}

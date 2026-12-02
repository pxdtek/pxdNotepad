namespace pxdVim;

/// <summary>What a piece of a line is, for its colour.</summary>
public enum Tok : byte { Text, Comment, String, Number, Keyword, Type, Function, Constant, Operator, Tag, Attr, Heading, Preproc, Variable, Added, Removed, Folder }

/// <summary>
/// A language, as much as colouring needs: its comments, strings and words. Kept small on purpose: a quick
/// line-by-line colouring (like Vim's own syntax files), not a parser.
/// </summary>
public sealed class Lang
{
    public string Name = "";
    public string[] LineComments = [];
    public (string Open, string Close)[] BlockComments = [];
    /// <summary>Strings that can run over lines: """ in Python, ` in JavaScript, @" "@ in PowerShell.</summary>
    public (string Open, string Close)[] LongStrings = [];
    public string Quotes = "\"'";
    public bool Backslash = true;          // \" inside a string
    public bool IgnoreCase;
    public bool CapsAreTypes;              // Name → a type (C#, Java, TypeScript…)
    public bool Preproc;                   // # at the start of a line (C, C#)
    public char Sigil;                     // $name (shell, PowerShell)
    public bool DashWords;                 // Get-ChildItem is one word (PowerShell)
    public HashSet<string> Keywords = [], Types = [], Constants = [];
    public Kind Special;
    /// <summary>How a line is commented out (gc): "// %s".</summary>
    public string CommentString = "# %s";

    public enum Kind { None, Markdown, Markup, Ini, Yaml, Json, Diff, Bat }
}

public static class Syntax
{
    private static HashSet<string> W(string words, bool ignoreCase = false) =>
        new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private const string CKeywords = "if else for while do switch case default break continue return goto sizeof typedef struct union enum static const extern volatile inline register auto";
    private static readonly Lang C = new()
    {
        Name = "c", LineComments = ["//"], BlockComments = [("/*", "*/")], Preproc = true, CommentString = "// %s",
        Keywords = W(CKeywords + " class namespace template typename public private protected virtual override new delete this try catch throw using operator friend constexpr noexcept nullptr_t co_await co_return"),
        Types = W("int char short long float double void bool unsigned signed size_t uint8_t uint16_t uint32_t uint64_t int8_t int16_t int32_t int64_t wchar_t std string vector auto"),
        Constants = W("NULL nullptr true false TRUE FALSE"),
    };
    private static readonly Lang CSharp = new()
    {
        Name = "cs", LineComments = ["//"], BlockComments = [("/*", "*/")], LongStrings = [("\"\"\"", "\"\"\"")], Preproc = true, CapsAreTypes = true, CommentString = "// %s",
        Keywords = W("abstract as base break case catch checked class const continue default delegate do else enum event explicit extern finally fixed for foreach goto if implicit in interface internal is lock namespace new operator out override params private protected public readonly ref return sealed sizeof stackalloc static struct switch this throw try typeof unchecked unsafe using virtual volatile while async await var yield get set init when where record required file scoped with and or not nameof partial global"),
        Types = W("bool byte char decimal double float int long object sbyte short string uint ulong ushort void dynamic nint nuint"),
        Constants = W("true false null value"),
    };
    private static readonly Lang Java = new()
    {
        Name = "java", LineComments = ["//"], BlockComments = [("/*", "*/")], CapsAreTypes = true, CommentString = "// %s",
        Keywords = W("abstract assert break case catch class continue default do else enum extends final finally for if implements import instanceof interface native new package private protected public return static super switch synchronized this throw throws transient try volatile while var record sealed permits yield fun val when object companion data override open internal lateinit suspend in is as by init"),
        Types = W("boolean byte char double float int long short void String Int Long Boolean Double Float Unit Any"),
        Constants = W("true false null"),
    };
    private static readonly Lang Js = new()
    {
        Name = "js", LineComments = ["//"], BlockComments = [("/*", "*/")], LongStrings = [("`", "`")], CapsAreTypes = true, CommentString = "// %s",
        Keywords = W("async await break case catch class const continue debugger default delete do else export extends finally for from function if import in instanceof let new of return static super switch this throw try typeof var void while with yield as type interface enum implements declare namespace readonly private public protected abstract keyof satisfies"),
        Types = W("string number boolean any unknown never object symbol bigint"),
        Constants = W("true false null undefined NaN Infinity"),
    };
    private static readonly Lang Go = new()
    {
        Name = "go", LineComments = ["//"], BlockComments = [("/*", "*/")], LongStrings = [("`", "`")], CommentString = "// %s",
        Keywords = W("break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var"),
        Types = W("bool byte complex64 complex128 error float32 float64 int int8 int16 int32 int64 rune string uint uint8 uint16 uint32 uint64 uintptr any"),
        Constants = W("true false nil iota"),
    };
    private static readonly Lang Rust = new()
    {
        Name = "rust", LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = "\"", CapsAreTypes = true, CommentString = "// %s",
        Keywords = W("as async await break const continue crate dyn else enum extern fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait type unsafe use where while"),
        Types = W("bool char f32 f64 i8 i16 i32 i64 i128 isize str u8 u16 u32 u64 u128 usize String Vec Option Result Box"),
        Constants = W("true false None Some Ok Err"),
    };
    private static readonly Lang Swift = new()
    {
        Name = "swift", LineComments = ["//"], BlockComments = [("/*", "*/")], LongStrings = [("\"\"\"", "\"\"\"")], Quotes = "\"", CapsAreTypes = true, CommentString = "// %s",
        Keywords = W("class struct enum protocol extension func var let if else guard switch case default for in while repeat return break continue import init deinit self super static private public internal fileprivate open throws throw try catch do as is async await some any where"),
        Constants = W("true false nil"),
    };
    private static readonly Lang Css = new()
    {
        Name = "css", BlockComments = [("/*", "*/")], LineComments = [], DashWords = true, CommentString = "/* %s */",
        Keywords = W("important media import keyframes font-face supports from to"),
    };
    private static readonly Lang Python = new()
    {
        Name = "python", LineComments = ["#"], LongStrings = [("\"\"\"", "\"\"\""), ("'''", "'''")], CapsAreTypes = true, CommentString = "# %s",
        Keywords = W("and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield match case self cls print"),
        Types = W("int float str bool list dict set tuple bytes object type"),
        Constants = W("True False None"),
    };
    private static readonly Lang Ruby = new()
    {
        Name = "ruby", LineComments = ["#"], BlockComments = [("=begin", "=end")], CapsAreTypes = true, CommentString = "# %s",
        Keywords = W("alias and begin break case class def defined? do else elsif end ensure for if in module next not or redo rescue retry return self super then undef unless until when while yield require attr_accessor puts"),
        Constants = W("true false nil"),
    };
    private static readonly Lang Lua = new()
    {
        Name = "lua", LineComments = ["--"], BlockComments = [("--[[", "]]")], LongStrings = [("[[", "]]")], CommentString = "-- %s",
        Keywords = W("and break do else elseif end for function goto if in local not or repeat return then until while"),
        Constants = W("true false nil"),
    };
    private static readonly Lang Shell = new()
    {
        Name = "sh", LineComments = ["#"], Sigil = '$', CommentString = "# %s",
        Keywords = W("if then else elif fi case esac for while until do done in function return exit local export readonly unset shift break continue echo source set declare"),
        Constants = W("true false"),
    };
    private static readonly Lang PowerShell = new()
    {
        Name = "ps1", LineComments = ["#"], BlockComments = [("<#", "#>")], LongStrings = [("@\"", "\"@"), ("@'", "'@")], Sigil = '$', DashWords = true, IgnoreCase = true, Backslash = false, CommentString = "# %s",
        Keywords = W("begin break catch class continue data define do dynamicparam else elseif end enum exit filter finally for foreach from function hidden if in param process return static switch throw trap try until using var while workflow -eq -ne -gt -ge -lt -le -like -notlike -match -notmatch -contains -notcontains -in -notin -replace -and -or -not -is -isnot -as -f", true),
        Constants = W("$true $false $null", true),
    };
    private static readonly Lang Bat = new()
    {
        Name = "bat", LineComments = ["::", "rem ", "REM ", "@rem ", "@REM "], IgnoreCase = true, Backslash = false, Quotes = "\"", Special = Lang.Kind.Bat, CommentString = "REM %s",
        Keywords = W("if else for in do goto call exit set setlocal endlocal echo not exist defined errorlevel equ neq lss leq gtr geq pushd popd shift start cd copy del move mkdir rmdir", true),
    };
    private static readonly Lang Sql = new()
    {
        Name = "sql", LineComments = ["--"], BlockComments = [("/*", "*/")], IgnoreCase = true, Backslash = false, Quotes = "'\"", CommentString = "-- %s",
        Keywords = W("select from where and or not insert into values update set delete create table index view drop alter add column primary key foreign references join left right inner outer on group by order having limit offset as distinct union all case when then else end is in like between exists default unique begin commit rollback transaction pragma", true),
        Types = W("int integer text varchar char real float double boolean blob date datetime timestamp numeric bigint", true),
        Constants = W("null true false", true),
    };
    private static readonly Lang Json = new() { Name = "json", LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = "\"", Special = Lang.Kind.Json, Constants = W("true false null"), CommentString = "// %s" };
    private static readonly Lang Yaml = new() { Name = "yaml", LineComments = ["#"], Special = Lang.Kind.Yaml, Backslash = false, Constants = W("true false null yes no on off ~", true), CommentString = "# %s" };
    private static readonly Lang Ini = new() { Name = "ini", LineComments = ["#", ";"], Special = Lang.Kind.Ini, Backslash = false, Constants = W("true false yes no on off", true), CommentString = "# %s" };
    private static readonly Lang Markdown = new() { Name = "markdown", Special = Lang.Kind.Markdown, BlockComments = [("<!--", "-->")], Quotes = "", CommentString = "<!-- %s -->" };
    private static readonly Lang Markup = new() { Name = "xml", Special = Lang.Kind.Markup, BlockComments = [("<!--", "-->")], Quotes = "", CommentString = "<!-- %s -->" };
    private static readonly Lang Diff = new() { Name = "diff", Special = Lang.Kind.Diff, Quotes = "", CommentString = "# %s" };
    private static readonly Lang Vimrc = new() { Name = "vim", LineComments = ["\""], Quotes = "'", Keywords = W("set let if else endif map nnoremap inoremap syntax colorscheme"), CommentString = "\" %s" };
    private static readonly Lang Plain = new() { Name = "text", Quotes = "", CommentString = "# %s" };
    /// <summary>A folder's listing (pxd . or :Explore): folders stand out.</summary>
    public static readonly Lang Folder = new() { Name = "folder", Quotes = "" };

    /// <summary>The language for a file, by its name.</summary>
    public static Lang For(string? path)
    {
        if (path is null) return Plain;
        var name = System.IO.Path.GetFileName(path).ToLowerInvariant();
        var ext = System.IO.Path.GetExtension(name).TrimStart('.');
        if (name is ".pxdrc" or "_pxdrc" or ".vimrc" or "_vimrc" or "init.vim") return Vimrc;
        if (name is ".gitignore" or ".gitattributes" or ".dockerignore" or "dockerfile" or "makefile" or ".env" or "requirements.txt") return name == ".env" ? Ini : Shell;
        if (name is ".editorconfig" or ".gitconfig" or ".npmrc") return Ini;
        return ext switch
        {
            "c" or "h" or "cpp" or "hpp" or "cc" or "cxx" or "hxx" or "ino" or "m" => C,
            "cs" or "csx" => CSharp,
            "java" or "kt" or "kts" or "scala" or "groovy" or "gradle" or "dart" => Java,
            "js" or "mjs" or "cjs" or "jsx" or "ts" or "mts" or "cts" or "tsx" or "vue" or "svelte" => Js,
            "go" => Go,
            "rs" => Rust,
            "swift" => Swift,
            "css" or "scss" or "less" => Css,
            "py" or "pyw" or "pyi" => Python,
            "rb" or "rake" or "gemspec" => Ruby,
            "lua" => Lua,
            "sh" or "bash" or "zsh" or "fish" or "ksh" => Shell,
            "ps1" or "psm1" or "psd1" => PowerShell,
            "bat" or "cmd" => Bat,
            "sql" => Sql,
            "json" or "jsonc" or "json5" or "webmanifest" or "babelrc" or "eslintrc" => Json,
            "yaml" or "yml" => Yaml,
            "ini" or "cfg" or "conf" or "toml" or "properties" or "reg" or "inf" or "env" => Ini,
            "md" or "markdown" or "mdx" => Markdown,
            "xml" or "html" or "htm" or "xhtml" or "xaml" or "axaml" or "svg" or "csproj" or "fsproj" or "vbproj" or "props" or "targets" or "nuspec" or "resx" or "config" or "manifest" or "plist" or "appxmanifest" => Markup,
            "diff" or "patch" => Diff,
            "vim" => Vimrc,
            _ => Plain,
        };
    }

    // state between lines: 0 = nothing open; 1.. = a block comment open (its index + 1); 100.. = a long string open;
    // 200 = a Markdown code block
    private const int LongBase = 100, Fence = 200;

    /// <summary>Colours one line. <paramref name="state"/> comes in from the line above and goes out to the next.</summary>
    public static Tok[] Line(Lang lang, string line, ref int state)
    {
        var t = new Tok[line.Length];
        if (lang == Plain) return t;
        if (lang == Folder) { if (line.EndsWith('/')) Array.Fill(t, Tok.Folder); return t; }
        switch (lang.Special)
        {
            case Lang.Kind.Markdown: Markdown_(line, t, ref state); return t;
            case Lang.Kind.Markup: Markup_(lang, line, t, ref state); return t;
            case Lang.Kind.Diff: Diff_(line, t); return t;
        }
        var i = 0;
        // carried over from the line above
        if (state is > 0 and < LongBase)
        {
            var close = lang.BlockComments[state - 1].Close;
            var end = line.IndexOf(close, StringComparison.Ordinal);
            if (end < 0) { Array.Fill(t, Tok.Comment); return t; }
            i = end + close.Length;
            Array.Fill(t, Tok.Comment, 0, i);
            state = 0;
        }
        else if (state >= LongBase && state - LongBase < lang.LongStrings.Length)
        {
            var close = lang.LongStrings[state - LongBase].Close;
            var end = IndexOfUnescaped(line, close, 0, lang.Backslash);
            if (end < 0) { Array.Fill(t, Tok.String); return t; }
            i = end + close.Length;
            Array.Fill(t, Tok.String, 0, i);
            state = 0;
        }
        else state = 0;

        var firstWord = true;
        var trimmedStart = line.Length - line.TrimStart().Length;
        if (lang.Preproc && trimmedStart < line.Length && line[trimmedStart] == '#' && i == 0)
        {
            // #include, #if…; a comment after it still counts as one
            var cmt = line.IndexOf("//", trimmedStart, StringComparison.Ordinal);
            var stop = cmt < 0 ? line.Length : cmt;
            Array.Fill(t, Tok.Preproc, trimmedStart, stop - trimmedStart);
            if (cmt >= 0) Array.Fill(t, Tok.Comment, cmt, line.Length - cmt);
            return t;
        }
        if (lang.Special == Lang.Kind.Ini && trimmedStart < line.Length && line[trimmedStart] == '[')
        {
            Array.Fill(t, Tok.Heading, trimmedStart, line.Length - trimmedStart);
            return t;
        }
        if (lang.Special == Lang.Kind.Bat && trimmedStart < line.Length && line[trimmedStart] == ':' && !line.AsSpan(trimmedStart).StartsWith("::"))
        {
            Array.Fill(t, Tok.Function, trimmedStart, line.Length - trimmedStart);
            return t;
        }

        while (i < line.Length)
        {
            var ch = line[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }

            // comments
            var comment = lang.LineComments.FirstOrDefault(p => At(line, i, p, lang.IgnoreCase) && (p != "#" || lang.Special != Lang.Kind.Yaml || i == 0 || char.IsWhiteSpace(line[i - 1])));
            if (comment is not null && (lang.Special != Lang.Kind.Bat || line[..i].Trim().Length == 0 || line[..i].TrimEnd().EndsWith('&')))
            {
                Array.Fill(t, Tok.Comment, i, line.Length - i);
                return t;
            }
            var opened = false;
            for (var b = 0; b < lang.BlockComments.Length; b++)
            {
                var (open, close) = lang.BlockComments[b];
                if (!At(line, i, open, false)) continue;
                if (open == "=begin" && i != 0) continue;
                var end = line.IndexOf(close, i + open.Length, StringComparison.Ordinal);
                var stop = end < 0 ? line.Length : end + close.Length;
                Array.Fill(t, Tok.Comment, i, stop - i);
                if (end < 0) state = b + 1;
                i = stop;
                opened = true;
                break;
            }
            if (opened) { if (state != 0) return t; continue; }
            for (var s = 0; s < lang.LongStrings.Length; s++)
            {
                var (open, close) = lang.LongStrings[s];
                if (!At(line, i, open, false)) continue;
                if (open is "@\"" or "@'" && line.AsSpan(i + 2).Trim().Length > 0) continue;   // (a here-string starts at the end of a line)
                var end = IndexOfUnescaped(line, close, i + open.Length, lang.Backslash);
                var stop = end < 0 ? line.Length : end + close.Length;
                Array.Fill(t, Tok.String, i, stop - i);
                if (end < 0) state = LongBase + s;
                i = stop;
                opened = true;
                break;
            }
            if (opened) { if (state != 0) return t; continue; }

            // strings
            if (lang.Quotes.Contains(ch) && !(ch == '\'' && lang == Rust))
            {
                var end = i + 1;
                while (end < line.Length && line[end] != ch)
                {
                    if (lang.Backslash && line[end] == '\\') end++;
                    else if (!lang.Backslash && lang == PowerShell && line[end] == '`') end++;
                    end++;
                }
                var stop = Math.Min(line.Length, end + 1);
                // a JSON key: "name": …
                var kind = Tok.String;
                if (lang.Special is Lang.Kind.Json or Lang.Kind.Yaml && NextNonSpace(line, stop) == ':') kind = Tok.Attr;
                Array.Fill(t, kind, i, stop - i);
                if (lang.Sigil == '$' && ch == '"') Interpolate(line, t, i, stop);
                i = stop;
                firstWord = false;
                continue;
            }
            if (lang == CSharp && ch is '@' or '$' && i + 1 < line.Length && line[i + 1] == '"')
            {
                var end = i + 2;
                while (end < line.Length && line[end] != '"') { if (ch == '$' && line[end] == '\\') end++; end++; }
                var stop = Math.Min(line.Length, end + 1);
                Array.Fill(t, Tok.String, i, stop - i);
                i = stop;
                continue;
            }

            // numbers
            if (char.IsAsciiDigit(ch) || (ch == '.' && i + 1 < line.Length && char.IsAsciiDigit(line[i + 1]) && (i == 0 || !IsWord(line[i - 1]))))
            {
                if (i > 0 && IsWord(line[i - 1])) { i++; continue; }
                var end = i + 1;
                while (end < line.Length && (char.IsAsciiLetterOrDigit(line[end]) || line[end] is '_' or '.' && !(line[end] == '.' && end + 1 < line.Length && line[end + 1] == '.'))) end++;
                Array.Fill(t, Tok.Number, i, end - i);
                i = end;
                firstWord = false;
                continue;
            }

            // $variables
            if (lang.Sigil != '\0' && ch == lang.Sigil && i + 1 < line.Length && (IsWord(line[i + 1]) || line[i + 1] is '{' or '(' or '?' or '_' or '@' or '#'))
            {
                var end = i + 1;
                if (line[end] == '{') { var close = line.IndexOf('}', end); end = close < 0 ? line.Length : close + 1; }
                else if (line[end] == '(') end++;
                else { end++; while (end < line.Length && (IsWord(line[end]) || line[end] == ':' && lang == PowerShell)) end++; }
                var word = line[i..end];
                Array.Fill(t, lang.Constants.Contains(word) ? Tok.Constant : Tok.Variable, i, end - i);
                i = end;
                continue;
            }
            if (lang.Special == Lang.Kind.Bat && ch == '%')
            {
                var close = line.IndexOf('%', i + 1);
                var end = close < 0 ? i + 1 : close + 1;
                if (close > i + 1 && line[(i + 1)..close].All(c => IsWord(c) || c is '~' or ':')) { Array.Fill(t, Tok.Variable, i, end - i); i = end; continue; }
                if (i + 2 < line.Length && line[i + 1] == '%' && char.IsLetter(line[i + 2])) { Array.Fill(t, Tok.Variable, i, 3); i += 3; continue; }
            }

            // words
            if (IsWord(ch) || ch == '@' && lang == Python || (lang.DashWords && ch == '-' && i + 1 < line.Length && char.IsLetter(line[i + 1]) && (i == 0 || !IsWord(line[i - 1]))))
            {
                var end = i + 1;
                while (end < line.Length && (IsWord(line[end]) || (lang.DashWords && line[end] == '-' && end + 1 < line.Length && char.IsLetter(line[end + 1])) || (lang == Ruby && line[end] == '?'))) end++;
                var word = line[i..end];
                var kind = Tok.Text;
                if (word.StartsWith('@')) kind = Tok.Preproc;
                else if (lang.Keywords.Contains(word)) kind = Tok.Keyword;
                else if (lang.Types.Contains(word)) kind = Tok.Type;
                else if (lang.Constants.Contains(word)) kind = Tok.Constant;
                else if (lang.Special is Lang.Kind.Ini or Lang.Kind.Yaml && firstWord && NextNonSpace(line, end) is '=' or ':') kind = Tok.Attr;
                else if (lang == Css && NextNonSpace(line, end) == ':' && line.AsSpan(end).IndexOf(';') >= 0) kind = Tok.Attr;
                else if (NextNonSpace(line, end) == '(' && lang.Special == Lang.Kind.None) kind = Tok.Function;
                else if (lang == PowerShell && word.Contains('-') && char.IsLetter(word[0])) kind = Tok.Function;
                else if (lang.CapsAreTypes && char.IsUpper(word[0]) && word.Any(char.IsLower)) kind = Tok.Type;
                else if (lang.CapsAreTypes && word.Length > 1 && word.All(c => char.IsUpper(c) || c == '_' || char.IsDigit(c))) kind = Tok.Constant;
                Array.Fill(t, kind, i, end - i);
                i = end;
                firstWord = false;
                continue;
            }

            // operators
            if ("+-*/%=<>!&|^~?:".Contains(ch) && lang.Special is Lang.Kind.None or Lang.Kind.Json) t[i] = Tok.Operator;
            else if (lang.Special == Lang.Kind.Yaml && ch == '-' && line[..i].Trim().Length == 0) t[i] = Tok.Operator;
            else if (lang.Special == Lang.Kind.Ini && ch == '=') t[i] = Tok.Operator;
            if (ch != ' ') firstWord = firstWord && ch == '-';
            i++;
        }
        return t;
    }

    private static void Interpolate(string line, Tok[] t, int from, int to)
    {
        for (var i = from + 1; i < to - 1; i++)
        {
            if (line[i] != '$' || i + 1 >= to - 1 || !(IsWord(line[i + 1]) || line[i + 1] is '{' or '(')) continue;
            var end = i + 1;
            if (line[end] is '{' or '(') { var close = line.IndexOf(line[end] == '{' ? '}' : ')', end); end = close < 0 || close >= to ? to - 1 : close + 1; }
            else while (end < to - 1 && IsWord(line[end])) end++;
            Array.Fill(t, Tok.Variable, i, end - i);
            i = end - 1;
        }
    }

    private static void Markdown_(string line, Tok[] t, ref int state)
    {
        var trimmed = line.TrimStart();
        var indent = line.Length - trimmed.Length;
        if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
        {
            Array.Fill(t, Tok.Preproc);
            state = state == Fence ? 0 : Fence;
            return;
        }
        if (state == Fence) { Array.Fill(t, Tok.String); return; }
        if (state == 1)
        {
            var end = line.IndexOf("-->", StringComparison.Ordinal);
            if (end < 0) { Array.Fill(t, Tok.Comment); return; }
            Array.Fill(t, Tok.Comment, 0, end + 3);
            state = 0;
            return;
        }
        if (trimmed.StartsWith("<!--"))
        {
            Array.Fill(t, Tok.Comment);
            if (!line.Contains("-->")) state = 1;
            return;
        }
        if (trimmed.StartsWith('#')) { Array.Fill(t, Tok.Heading); return; }
        if (trimmed.StartsWith('>')) { Array.Fill(t, Tok.Comment); return; }
        if (trimmed is "---" or "***" or "___" || (trimmed.Length >= 3 && trimmed.All(c => c is '=' or '-') )) { Array.Fill(t, Tok.Operator); return; }
        if (line.StartsWith("    ") || line.StartsWith('\t')) { if (trimmed.Length > 0 && !IsListMark(trimmed)) { Array.Fill(t, Tok.String); return; } }
        // a list mark: - * + 1.
        if (IsListMark(trimmed))
        {
            var len = trimmed.IndexOf(' ');
            Array.Fill(t, Tok.Operator, indent, len);
            if (trimmed.Length > len + 3 && trimmed[(len + 1)..].StartsWith("[ ]") || trimmed[(len + 1)..].StartsWith("[x]") || trimmed[(len + 1)..].StartsWith("[X]"))
                Array.Fill(t, Tok.Keyword, indent + len + 1, 3);
        }
        for (var i = 0; i < line.Length; i++)
        {
            switch (line[i])
            {
                case '`':
                    {
                        var end = line.IndexOf('`', i + 1);
                        if (end < 0) break;
                        Array.Fill(t, Tok.String, i, end - i + 1);
                        i = end;
                        break;
                    }
                case '[':
                    {
                        var close = line.IndexOf(']', i + 1);
                        if (close < 0) break;
                        if (close + 1 < line.Length && line[close + 1] == '(' && line.IndexOf(')', close) is var paren and > 0)
                        {
                            Array.Fill(t, Tok.Function, i, close - i + 1);
                            Array.Fill(t, Tok.Attr, close + 1, paren - close);
                            i = paren;
                        }
                        break;
                    }
                case '*': case '_':
                    {
                        var mark = line[i];
                        var dbl = i + 1 < line.Length && line[i + 1] == mark;
                        var m = dbl ? new string(mark, 2) : mark.ToString();
                        if (i + m.Length >= line.Length || char.IsWhiteSpace(line[i + m.Length])) break;
                        if (mark == '_' && i > 0 && IsWord(line[i - 1])) break;
                        var end = line.IndexOf(m, i + m.Length, StringComparison.Ordinal);
                        if (end < 0) break;
                        Array.Fill(t, dbl ? Tok.Keyword : Tok.Type, i, end + m.Length - i);
                        i = end + m.Length - 1;
                        break;
                    }
                case 'h':
                    if (line.AsSpan(i).StartsWith("http://") || line.AsSpan(i).StartsWith("https://"))
                    {
                        var end = i;
                        while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] is not (')' or '>' or ']')) end++;
                        if (t[i] == Tok.Text) Array.Fill(t, Tok.Attr, i, end - i);
                        i = end - 1;
                    }
                    break;
            }
        }
    }

    private static bool IsListMark(string trimmed)
    {
        if (trimmed.Length >= 2 && trimmed[0] is '-' or '*' or '+' && trimmed[1] == ' ') return true;
        var d = 0;
        while (d < trimmed.Length && char.IsAsciiDigit(trimmed[d])) d++;
        return d > 0 && d + 1 < trimmed.Length && trimmed[d] is '.' or ')' && trimmed[d + 1] == ' ';
    }

    private static void Markup_(Lang lang, string line, Tok[] t, ref int state)
    {
        var i = 0;
        if (state == 1)
        {
            var end = line.IndexOf("-->", StringComparison.Ordinal);
            if (end < 0) { Array.Fill(t, Tok.Comment); return; }
            i = end + 3;
            Array.Fill(t, Tok.Comment, 0, i);
            state = 0;
        }
        // state 2: inside a tag that runs over lines (its attributes)
        var inTag = state == 2;
        state = 0;
        while (i < line.Length)
        {
            var ch = line[i];
            if (!inTag)
            {
                if (At(line, i, "<!--", false))
                {
                    var end = line.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    var stop = end < 0 ? line.Length : end + 3;
                    Array.Fill(t, Tok.Comment, i, stop - i);
                    if (end < 0) { state = 1; return; }
                    i = stop;
                    continue;
                }
                if (ch == '<' && i + 1 < line.Length && (char.IsLetter(line[i + 1]) || line[i + 1] is '/' or '?' or '!'))
                {
                    var end = i + 1;
                    while (end < line.Length && (IsWord(line[end]) || line[end] is '/' or '?' or '!' or ':' or '.' or '-')) end++;
                    Array.Fill(t, Tok.Tag, i, end - i);
                    i = end;
                    inTag = true;
                    continue;
                }
                if (ch == '&')
                {
                    var semi = line.IndexOf(';', i);
                    if (semi > i && semi - i < 10) { Array.Fill(t, Tok.Constant, i, semi - i + 1); i = semi + 1; continue; }
                }
                i++;
                continue;
            }
            if (ch is '>' || (ch is '/' or '?' && i + 1 < line.Length && line[i + 1] == '>'))
            {
                var len = ch == '>' ? 1 : 2;
                Array.Fill(t, Tok.Tag, i, len);
                i += len;
                inTag = false;
                continue;
            }
            if (ch is '"' or '\'')
            {
                var end = line.IndexOf(ch, i + 1);
                var stop = end < 0 ? line.Length : end + 1;
                Array.Fill(t, Tok.String, i, stop - i);
                i = stop;
                continue;
            }
            if (IsWord(ch))
            {
                var end = i + 1;
                while (end < line.Length && (IsWord(line[end]) || line[end] is ':' or '-' or '.')) end++;
                Array.Fill(t, Tok.Attr, i, end - i);
                i = end;
                continue;
            }
            if (ch == '=') t[i] = Tok.Operator;
            i++;
        }
        if (inTag) state = 2;
    }

    private static void Diff_(string line, Tok[] t)
    {
        if (line.Length == 0) return;
        var kind = line.StartsWith("+++") || line.StartsWith("---") ? Tok.Heading
            : line[0] == '+' ? Tok.Added
            : line[0] == '-' ? Tok.Removed
            : line.StartsWith("@@") ? Tok.Function
            : line.StartsWith("diff ") || line.StartsWith("index ") ? Tok.Keyword
            : Tok.Text;
        Array.Fill(t, kind);
    }

    private static bool At(string line, int i, string what, bool ignoreCase) =>
        what.Length > 0 && string.Compare(line, i, what, 0, what.Length, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0 && i + what.Length <= line.Length;

    private static int IndexOfUnescaped(string line, string what, int from, bool backslash)
    {
        for (var i = from; i <= line.Length - what.Length; i++)
        {
            if (backslash && line[i] == '\\') { i++; continue; }
            if (string.CompareOrdinal(line, i, what, 0, what.Length) == 0) return i;
        }
        return -1;
    }

    private static char NextNonSpace(string line, int i)
    {
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        return i < line.Length ? line[i] : '\0';
    }

    public static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
}

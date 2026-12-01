using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using pxdNotepad.Images;

namespace pxdNotepad.Editor;

/// <summary>
/// A note's rich text as compact JSON (what's stored and synced), and back. Only what the editor offers is kept: per-run
/// font, size, colour, highlight, bold/italic/underline/strike; paragraph alignment, indent and size; bullet and
/// numbered lists; line breaks; images (by id, with the width they're shown at). Anything else that gets pasted in
/// (tables, sections, links) is kept as its text and formatting.
///
///   {"v":1,"b":[{"p":[{"t":"Hello","z":24,"w":700,"c":"#FF3B30"},{"br":1},{"img":"…","w":320}],"a":"c"},
///                {"l":"disc","i":[[{"p":[…]}],[…]]}, {"l":"check","k":[1,0],"i":[…]}]}
///
/// ("check" is a checklist, "k" which of its items are checked. A version from before them shows it with bullets.)
/// </summary>
public static class DocSerializer
{
    public const string ClipboardFormat = "pxdNotepad.Fragment";

    /// <summary>
    /// Blurred text is marked with this (all but invisible) background, a formatting WPF keeps when text is edited,
    /// split or pasted. It's saved as "x":1, drawn blurred by BlurLayer, and kept out of search and previews.
    /// </summary>
    public static readonly Color BlurColor = Color.FromArgb(1, 0x0B, 0x1E, 0x55);
    public static readonly SolidColorBrush BlurBrush = MakeBlurBrush();

    private static SolidColorBrush MakeBlurBrush()
    {
        var b = new SolidColorBrush(BlurColor);
        b.Freeze();
        return b;
    }

    public static bool IsBlurred(Inline r) => Highlight(r) is { } c && c == BlurColor;

    /// <summary>What previews and search get instead of blurred text.</summary>
    public const string Masked = "••••••";

    private sealed class Ctx
    {
        public required FlowDocument Doc;
        public TextPointer? From, To;
        public ImageStore? Store;
        public readonly StringBuilder Plain = new();
        public bool Any;
    }

    /// <summary>The document (or just From..To of it) as JSON; <paramref name="plain"/> gets its text for search.</summary>
    public static string Write(FlowDocument doc, ImageStore? store, out string plain, TextPointer? from = null, TextPointer? to = null, bool daily = false)
    {
        var ctx = new Ctx { Doc = doc, From = from, To = to, Store = store };
        var buf = new ArrayBufferWriter<byte>(4096);
        using (var w = new Utf8JsonWriter(buf))
        {
            w.WriteStartObject();
            w.WriteNumber("v", 1);
            if (daily) w.WriteNumber("daily", 1);
            w.WriteStartArray("b");
            WriteBlocks(w, doc.Blocks, ctx);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        plain = ctx.Plain.ToString().TrimEnd('\n');
        return Encoding.UTF8.GetString(buf.WrittenSpan);
    }

    private static bool Outside(TextElement e, Ctx c) =>
        (c.From is not null && e.ContentEnd.CompareTo(c.From) < 0) || (c.To is not null && e.ContentStart.CompareTo(c.To) > 0);

    private static void WriteBlocks(Utf8JsonWriter w, BlockCollection blocks, Ctx c)
    {
        foreach (var b in blocks)
        {
            if (Outside(b, c)) continue;
            switch (b)
            {
                case Paragraph p:
                    WriteParagraph(w, p, c);
                    break;
                case List l:
                    w.WriteStartObject();
                    w.WriteString("l", Checklist.Is(l) ? "check" : Marker(l.MarkerStyle));
                    if (Checklist.Is(l))
                    {
                        w.WriteStartArray("k");
                        foreach (var item in l.ListItems)
                            if (!Outside(item, c)) w.WriteNumberValue(Checklist.Done(item) ? 1 : 0);
                        w.WriteEndArray();
                    }
                    if (l.StartIndex != 1) w.WriteNumber("s", l.StartIndex);
                    w.WriteStartArray("i");
                    foreach (var item in l.ListItems)
                    {
                        if (Outside(item, c)) continue;
                        w.WriteStartArray();
                        WriteBlocks(w, item.Blocks, c);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                    break;
                case Section s:
                    WriteBlocks(w, s.Blocks, c);
                    break;
                case Table t:
                    foreach (var g in t.RowGroups)
                        foreach (var row in g.Rows)
                            foreach (var cell in row.Cells)
                                WriteBlocks(w, cell.Blocks, c);
                    break;
                case BlockUIContainer u when Embedded.DateOf(u) is { } day:
                    w.WriteStartObject();
                    w.WriteString("d", day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                    w.WriteEndObject();
                    c.Plain.Append(DateDivider.SearchOf(day)).Append('\n');
                    break;
                case BlockUIContainer u:
                    if (ImageOf(u.Child, u.Tag, c) is { } img)
                    {
                        w.WriteStartObject();
                        w.WriteStartArray("p");
                        WriteImage(w, img.Id, img.Width);
                        w.WriteEndArray();
                        w.WriteEndObject();
                        c.Plain.Append('\n');
                    }
                    break;
            }
        }
    }

    private static void WriteParagraph(Utf8JsonWriter w, Paragraph p, Ctx c)
    {
        w.WriteStartObject();
        w.WriteStartArray("p");
        WriteInlines(w, p.Inlines, c);
        w.WriteEndArray();
        if (p.TextAlignment != TextAlignment.Left)
            w.WriteString("a", p.TextAlignment switch { TextAlignment.Center => "c", TextAlignment.Right => "r", _ => "j" });
        if (p.Margin.Left > 0.5) w.WriteNumber("ml", Math.Round(p.Margin.Left, 1));
        if (Math.Abs(p.FontSize - c.Doc.FontSize) > 0.01) w.WriteNumber("z", Math.Round(p.FontSize, 2));
        if (p.FontFamily.Source != c.Doc.FontFamily.Source) w.WriteString("f", p.FontFamily.Source);
        w.WriteEndObject();
        c.Plain.Append('\n');
    }

    private static void WriteInlines(Utf8JsonWriter w, InlineCollection inlines, Ctx c)
    {
        foreach (var i in inlines)
        {
            switch (i)
            {
                case Run r:
                    WriteRun(w, r, c);
                    break;
                case LineBreak lb:
                    if (c.From is not null && lb.ElementEnd.CompareTo(c.From) <= 0) break;
                    if (c.To is not null && lb.ElementStart.CompareTo(c.To) >= 0) break;
                    w.WriteStartObject();
                    w.WriteNumber("br", 1);
                    w.WriteEndObject();
                    c.Plain.Append('\n');
                    break;
                case Span s:
                    if (!Outside(s, c)) WriteInlines(w, s.Inlines, c);
                    break;
                case InlineUIContainer u:
                    if (c.From is not null && u.ElementStart.CompareTo(c.From) < 0) break;
                    if (c.To is not null && u.ElementEnd.CompareTo(c.To) > 0) break;
                    if (LinkShortener.Url(u) is { } url) WriteText(w, u, url, c);   // a shortened link is its whole address
                    else if (ImageOf(u.Child, u.Tag, c) is { } img)
                    {
                        WriteImage(w, img.Id, img.Width);
                        c.Plain.Append(' ');
                    }
                    break;
            }
        }
    }

    private static (string Id, double Width)? ImageOf(UIElement? child, object? tag, Ctx c)
    {
        if (child is ImageBox ib) return (ib.ImageId, ib.DisplayWidth);
        if (tag is ImageKeep keep) return (keep.Id, keep.Width);   // deleted and brought back by Undo: WPF keeps only this
        // A picture pasted from another program (Word, a web page): taken into the store.
        if (child is Image { Source: BitmapSource bmp } im && c.Store is not null)
            return (c.Store.Import(bmp), double.IsNaN(im.Width) ? Math.Min(bmp.PixelWidth, 640) : im.Width);
        return null;
    }

    private static void WriteImage(Utf8JsonWriter w, string id, double width)
    {
        w.WriteStartObject();
        w.WriteString("img", id);
        w.WriteNumber("w", Math.Round(width));
        w.WriteEndObject();
    }

    private static void WriteRun(Utf8JsonWriter w, Run r, Ctx c)
    {
        var text = r.Text;
        if (c.From is not null || c.To is not null)
        {
            var s = r.ContentStart;
            int a = 0, b = text.Length;
            if (c.From is not null && c.From.CompareTo(s) > 0) a = Math.Min(text.Length, s.GetOffsetToPosition(c.From));
            if (c.To is not null && c.To.CompareTo(r.ContentEnd) < 0) b = Math.Max(0, Math.Min(text.Length, s.GetOffsetToPosition(c.To)));
            if (b <= a) return;
            text = text.Substring(a, b - a);
        }
        WriteText(w, r, text, c);
    }

    private static void WriteText(Utf8JsonWriter w, Inline r, string text, Ctx c)
    {
        if (text.Length == 0) return;
        var blurred = IsBlurred(r);
        c.Plain.Append(blurred ? Masked : text);
        w.WriteStartObject();
        w.WriteString("t", text);
        if (r.FontFamily.Source != c.Doc.FontFamily.Source) w.WriteString("f", r.FontFamily.Source);
        if (Math.Abs(r.FontSize - c.Doc.FontSize) > 0.01) w.WriteNumber("z", Math.Round(r.FontSize, 2));
        var weight = r.FontWeight.ToOpenTypeWeight();
        if (weight != 400) w.WriteNumber("w", weight);
        if (r.FontStyle != FontStyles.Normal) w.WriteNumber("i", 1);
        if (r.Foreground is SolidColorBrush fg && c.Doc.Foreground is SolidColorBrush df && fg.Color != df.Color)
            w.WriteString("c", Hex(fg.Color));
        if (blurred) w.WriteNumber("x", 1);
        else if (Highlight(r) is { } hl) w.WriteString("h", Hex(hl));
        Decorations(r, out var u, out var st);
        if (u) w.WriteNumber("u", 1);
        if (st) w.WriteNumber("s", 1);
        if (r.BaselineAlignment == BaselineAlignment.Superscript) w.WriteNumber("sup", 1);
        else if (r.BaselineAlignment == BaselineAlignment.Subscript) w.WriteNumber("sub", 1);
        w.WriteEndObject();
    }

    private static Color? Highlight(Inline r)
    {
        for (DependencyObject? e = r; e is Inline; e = ((Inline)e).Parent)
            if (e.ReadLocalValue(TextElement.BackgroundProperty) is SolidColorBrush b && b.Color.A > 0)
                return b.Color;
        return null;
    }

    private static void Decorations(Inline r, out bool underline, out bool strike)
    {
        underline = strike = false;
        for (DependencyObject? e = r; e is Inline or Paragraph; e = (e as TextElement)?.Parent)
        {
            var decos = e is Inline i ? i.TextDecorations : ((Paragraph)e).TextDecorations;
            if (decos is null) continue;
            foreach (var d in decos)
            {
                if (d.Location == TextDecorationLocation.Underline) underline = true;
                else if (d.Location == TextDecorationLocation.Strikethrough) strike = true;
            }
        }
    }

    public static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private static string Marker(TextMarkerStyle m) => m switch
    {
        TextMarkerStyle.Decimal => "decimal",
        TextMarkerStyle.Circle => "circle",
        TextMarkerStyle.Square => "square",
        TextMarkerStyle.LowerLatin => "lower-latin",
        TextMarkerStyle.UpperLatin => "upper-latin",
        TextMarkerStyle.LowerRoman => "lower-roman",
        TextMarkerStyle.UpperRoman => "upper-roman",
        TextMarkerStyle.Box => "box",
        TextMarkerStyle.None => "none",
        _ => "disc",
    };

    private static TextMarkerStyle Marker(string? m) => m switch
    {
        "decimal" => TextMarkerStyle.Decimal,
        "circle" => TextMarkerStyle.Circle,
        "square" => TextMarkerStyle.Square,
        "lower-latin" => TextMarkerStyle.LowerLatin,
        "upper-latin" => TextMarkerStyle.UpperLatin,
        "lower-roman" => TextMarkerStyle.LowerRoman,
        "upper-roman" => TextMarkerStyle.UpperRoman,
        "box" => TextMarkerStyle.Box,
        "none" => TextMarkerStyle.None,
        _ => TextMarkerStyle.Disc,
    };

    // ── tabs ──

    /// <summary>
    /// A note with tabs: {"v":1,"tabs":[{"n":"Tab 1","b":[…]},{"n":"Ideas","b":[…]}]}. A note with one tab is written
    /// the plain way ({"v":1,"b":[…]}), so notes without tabs are exactly as before. Search text is every tab's text (not the tabs' names).
    /// </summary>
    public static string WriteTabs(IReadOnlyList<(string Name, FlowDocument Doc)> tabs, ImageStore? store, out string plain, bool daily = false)
    {
        if (tabs.Count == 1) return Write(tabs[0].Doc, store, out plain, daily: daily);
        var all = new StringBuilder();
        var buf = new ArrayBufferWriter<byte>(8192);
        using (var w = new Utf8JsonWriter(buf))
        {
            w.WriteStartObject();
            w.WriteNumber("v", 1);
            if (daily) w.WriteNumber("daily", 1);
            w.WriteStartArray("tabs");
            var index = 0;
            foreach (var (name, doc) in tabs)
            {
                var ctx = new Ctx { Doc = doc, Store = store };
                w.WriteStartObject();
                w.WriteString("n", name);
                w.WriteStartArray("b");
                WriteBlocks(w, doc.Blocks, ctx);
                w.WriteEndArray();
                w.WriteEndObject();
                if (index++ > 0) all.Append('\n').Append(Data.SearchEngine.TabMark).Append('\n');   // one mark between every two tabs, empty ones too
                all.Append(ctx.Plain.ToString().TrimEnd('\n'));
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        plain = all.ToString().TrimEnd('\n');
        return Encoding.UTF8.GetString(buf.WrittenSpan);
    }

    /// <summary>A note's tabs (name and blocks). A note without tabs is one tab called "Tab 1".</summary>
    public static List<(string Name, List<Block> Blocks)> ReadTabs(string json)
    {
        var list = new List<(string, List<Block>)>();
        if (!string.IsNullOrWhiteSpace(json) && json.Contains("\"tabs\""))
        {
            try
            {
                using var d = JsonDocument.Parse(json);
                if (d.RootElement.TryGetProperty("tabs", out var tabs) && tabs.ValueKind == JsonValueKind.Array)
                {
                    var i = 0;
                    foreach (var t in tabs.EnumerateArray())
                    {
                        i++;
                        var blocks = new List<Block>();
                        if (t.TryGetProperty("b", out var b)) ReadBlocks(b, blocks);
                        list.Add((t.TryGetProperty("n", out var n) && n.GetString() is { Length: > 0 } name ? name : $"Tab {i}", blocks));
                    }
                }
            }
            catch (JsonException)
            {
                list.Clear();
            }
        }
        if (list.Count == 0) list.Add(("Tab 1", ReadBlocks(json)));
        return list;
    }

    // ── reading ──

    /// <summary>Replaces the document's content with the note. Empty or damaged JSON gives one empty paragraph.</summary>
    public static void Read(FlowDocument doc, string json, string? fallbackText = null)
    {
        doc.Blocks.Clear();
        foreach (var b in ReadBlocks(json))
            doc.Blocks.Add(b);
        if (doc.Blocks.Count == 0)
            doc.Blocks.Add(string.IsNullOrEmpty(fallbackText) ? new Paragraph() : PlainParagraphs(doc, fallbackText));
    }

    private static Block PlainParagraphs(FlowDocument doc, string text)
    {
        var sec = new Section();
        foreach (var line in text.Split('\n'))
            sec.Blocks.Add(new Paragraph(new Run(line.TrimEnd('\r'))));
        return sec;
    }

    /// <summary>Whether the note has "Date each day's entries" on.</summary>
    public static bool ReadDaily(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || !json.Contains("\"daily\"")) return false;
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.TryGetProperty("daily", out var v) && v.ValueKind == JsonValueKind.Number && v.GetInt32() == 1;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static List<Block> ReadBlocks(string json)
    {
        var list = new List<Block>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var d = JsonDocument.Parse(json);
            if (d.RootElement.TryGetProperty("b", out var blocks))
                ReadBlocks(blocks, list);
        }
        catch (JsonException)
        {
            /* damaged: caller falls back */
        }
        return list;
    }

    private static void ReadBlocks(JsonElement arr, ICollection<Block> into)
    {
        foreach (var b in arr.EnumerateArray())
        {
            if (b.TryGetProperty("p", out var inl))
            {
                var p = new Paragraph();
                if (b.TryGetProperty("a", out var a))
                    p.TextAlignment = a.GetString() switch { "c" => TextAlignment.Center, "r" => TextAlignment.Right, "j" => TextAlignment.Justify, _ => TextAlignment.Left };
                if (b.TryGetProperty("ml", out var ml)) p.Margin = new Thickness(ml.GetDouble(), 0, 0, 0);
                if (b.TryGetProperty("z", out var z)) p.FontSize = Math.Clamp(z.GetDouble(), 1, 1000);
                if (b.TryGetProperty("f", out var f) && f.GetString() is { Length: > 0 } fs) p.FontFamily = FontCache.Get(fs);
                ReadInlines(inl, p.Inlines);
                into.Add(p);
            }
            else if (b.TryGetProperty("d", out var d) && DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
            {
                into.Add(Embedded.Divider(day));
            }
            else if (b.TryGetProperty("l", out var l))
            {
                var list = new List { MarkerStyle = Marker(l.GetString()) };
                var ticks = new List<bool>();
                if (l.GetString() == "check")
                {
                    Checklist.Make(list);
                    ticks = Ticks(b);
                }
                if (b.TryGetProperty("s", out var s)) list.StartIndex = Math.Max(1, s.GetInt32());
                if (b.TryGetProperty("i", out var items))
                    foreach (var item in items.EnumerateArray())
                    {
                        var li = new ListItem();
                        ReadBlocks(item, li.Blocks);
                        if (li.Blocks.Count == 0) li.Blocks.Add(new Paragraph());
                        if (list.ListItems.Count < ticks.Count) Checklist.Set(li, ticks[list.ListItems.Count]);
                        list.ListItems.Add(li);
                    }
                into.Add(list);
            }
        }
    }

    private static List<bool> Ticks(JsonElement list) =>
        list.TryGetProperty("k", out var k) && k.ValueKind == JsonValueKind.Array ? [.. k.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number && x.GetInt32() == 1)] : [];

    private static void ReadInlines(JsonElement arr, InlineCollection into)
    {
        foreach (var i in arr.EnumerateArray())
            if (MakeInline(i) is { } inline)
                into.Add(inline);
    }

    /// <summary>One inline from its JSON (also used to paste a fragment at the caret).</summary>
    public static Inline? MakeInline(JsonElement i, Func<string, string>? imageId = null)
    {
        if (i.TryGetProperty("t", out var t))
        {
            var r = new Run(t.GetString() ?? "");
            ApplyRunProps(r, i);
            return r;
        }
        if (i.TryGetProperty("br", out _)) return new LineBreak();
        if (i.TryGetProperty("img", out var img) && img.GetString() is { Length: > 0 } id)
        {
            var w = i.TryGetProperty("w", out var ww) ? ww.GetDouble() : 0;
            return Embedded.Image(new ImageBox(imageId?.Invoke(id) ?? id, w));
        }
        return null;
    }

    public static void ApplyRunProps(Run r, JsonElement i)
    {
        if (i.TryGetProperty("f", out var f) && f.GetString() is { Length: > 0 } fs) r.FontFamily = FontCache.Get(fs);
        if (i.TryGetProperty("z", out var z)) r.FontSize = Math.Clamp(z.GetDouble(), 1, 1000);
        if (i.TryGetProperty("w", out var w)) r.FontWeight = FontWeight.FromOpenTypeWeight(Math.Clamp(w.GetInt32(), 1, 999));
        if (i.TryGetProperty("i", out _)) r.FontStyle = FontStyles.Italic;
        if (i.TryGetProperty("c", out var c) && Brush(c.GetString()) is { } cb) r.Foreground = cb;
        if (i.TryGetProperty("x", out _)) r.Background = BlurBrush;
        else if (i.TryGetProperty("h", out var h) && Brush(h.GetString()) is { } hb) r.Background = hb;
        var u = i.TryGetProperty("u", out _);
        var s = i.TryGetProperty("s", out _);
        if (u || s)
        {
            var decos = new TextDecorationCollection();
            if (u) foreach (var d in TextDecorations.Underline) decos.Add(d);
            if (s) foreach (var d in TextDecorations.Strikethrough) decos.Add(d);
            decos.Freeze();
            r.TextDecorations = decos;
        }
        if (i.TryGetProperty("sup", out _)) r.BaselineAlignment = BaselineAlignment.Superscript;
        else if (i.TryGetProperty("sub", out _)) r.BaselineAlignment = BaselineAlignment.Subscript;
    }

    private static readonly Dictionary<string, SolidColorBrush> Brushes = [];

    public static SolidColorBrush? Brush(string? hex)
    {
        if (string.IsNullOrEmpty(hex)) return null;
        if (Brushes.TryGetValue(hex, out var b)) return b;
        try
        {
            b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            Brushes[hex] = b;
            return b;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>A line of a pasted fragment: its paragraph, and the list it was in (0: none).</summary>
    public readonly record struct FragmentLine(JsonElement P, int List, string Kind, bool Done);

    /// <summary>A pasted fragment, flattened to its paragraphs (a list becomes its items' paragraphs).</summary>
    public static List<FragmentLine> FragmentParagraphs(JsonDocument d)
    {
        var list = new List<FragmentLine>();
        var lists = 0;
        void Walk(JsonElement arr, int no, string kind, bool done)
        {
            foreach (var b in arr.EnumerateArray())
            {
                if (b.TryGetProperty("p", out _)) list.Add(new FragmentLine(b, no, kind, done));
                else if (b.TryGetProperty("i", out var items))
                {
                    var own = b.TryGetProperty("l", out var l) ? l.GetString() ?? "disc" : "disc";
                    var ticks = Ticks(b);
                    var n = 0;
                    // a list inside a list of the same kind goes in with it (pasting has no levels)
                    var id = no > 0 && own == kind ? no : ++lists;
                    foreach (var item in items.EnumerateArray())
                    {
                        Walk(item, id, own, n < ticks.Count && ticks[n]);
                        n++;
                    }
                }
            }
        }
        if (d.RootElement.TryGetProperty("b", out var blocks)) Walk(blocks, 0, "", false);
        return list;
    }

    /// <summary>Makes a list the kind a note says it is.</summary>
    public static void SetKind(List l, string kind)
    {
        if (kind == "check") Checklist.Make(l);
        else l.MarkerStyle = Marker(kind);
    }
}

/// <summary>FontFamily objects, made once per name.</summary>
public static class FontCache
{
    private static readonly Dictionary<string, FontFamily> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static FontFamily Get(string name)
    {
        if (!Cache.TryGetValue(name, out var f))
            Cache[name] = f = new FontFamily(name);
        return f;
    }
}

using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace pxdNotepad.Editor;

/// <summary>
/// A web link shown short, in a bubble: "icy-veins.com..." ("icy-veins.com" when the link is just the site). Only how
/// it's shown: the note is saved, searched and copied with the whole address (see DocSerializer). It's the child of an
/// InlineUIContainer, whose Tag is the address too, so nothing that loses the bubble can lose the link.
/// </summary>
public sealed class LinkChip : FrameworkElement
{
    private static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(LinkChip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(LinkChip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private const double PadX = 8;
    private FormattedText? _text;
    private double _baseline;

    /// <summary>A bubble was clicked (edit: with Ctrl).</summary>
    public static event Action<LinkChip, bool>? Clicked;

    public string Url { get; }
    public string Label { get; }

    public LinkChip(string url)
    {
        Url = url;
        Label = Short(url) ?? url;
        Cursor = Cursors.Hand;
        ToolTip = url + "\nClick to open · Ctrl+click to edit";
        SetResourceReference(FillProperty, "AccentSoft");
        SetResourceReference(InkProperty, "Accent");
    }

    public FoundLink Link => new(0, Url.Length, LinkKind.Web, Url);

    /// <summary>
    /// The site, without "www."; "..." after it when the link goes anywhere but the site's front page. The site is the
    /// one it really opens (in "https://bank.com@evil.net/" that's evil.net). Null: not an address to shorten.
    /// </summary>
    public static string? Short(string url)
    {
        if (!Uri.TryCreate(new FoundLink(0, url.Length, LinkKind.Web, url).Target, UriKind.Absolute, out var u) || u.Host.Length == 0) return null;
        var host = u.IdnHost;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && host.Length > 4) host = host[4..];
        if (!u.IsDefaultPort) host += ":" + u.Port.ToString(CultureInfo.InvariantCulture);
        var front = u.PathAndQuery is "/" or "" && u.Fragment.Length == 0;
        return front ? host : host + "...";
    }

    /// <summary>The bubble's container, with the formatting of the text it stands for.</summary>
    public static InlineUIContainer Wrap(string url, Inline like, TextPointer at)
    {
        var c = new InlineUIContainer(new LinkChip(url), at) { Tag = url };
        CopyLook(like, c);
        return c;
    }

    private static readonly DependencyProperty[] Look =
    [
        TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.FontWeightProperty, TextElement.FontStyleProperty,
        TextElement.ForegroundProperty, TextElement.BackgroundProperty, Inline.TextDecorationsProperty, Inline.BaselineAlignmentProperty,
    ];

    internal static void CopyLook(Inline from, Inline to)
    {
        foreach (var p in Look)
            if (from.ReadLocalValue(p) is var v && v != DependencyProperty.UnsetValue)
                to.SetValue(p, from.GetValue(p));
    }

    internal static bool SameLook(Inline a, Inline b) => Look.All(p => Equals(a.GetValue(p), b.GetValue(p)) || (a.GetValue(p) is SolidColorBrush x && b.GetValue(p) is SolidColorBrush y && x.Color == y.Color));

    protected override Size MeasureOverride(Size available)
    {
        var family = TextElement.GetFontFamily(this);
        var size = TextElement.GetFontSize(this);
        _text = new FormattedText(Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(family, TextElement.GetFontStyle(this), TextElement.GetFontWeight(this), FontStretches.Normal), size * 0.93, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // As tall as the line it's on, sitting on the same baseline as the words around it.
        _baseline = family.Baseline * size;
        System.Windows.Controls.TextBlock.SetBaselineOffset(this, _baseline);
        if (Parent is System.Windows.Controls.Grid inside) System.Windows.Controls.TextBlock.SetBaselineOffset(inside, _baseline);   // (brought back by Undo)
        return new Size(Math.Ceiling(_text.WidthIncludingTrailingWhitespace + PadX * 2 + 2), Math.Ceiling(family.LineSpacing * size));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_text is null) return;
        var ink = (Brush?)GetValue(InkProperty) ?? Brushes.Gray;
        var box = new Rect(1.5, 0.5, Math.Max(0, RenderSize.Width - 3), Math.Max(0, RenderSize.Height - 1));
        dc.PushOpacity(IsMouseOver ? 1 : 0.92);
        dc.DrawRoundedRectangle((Brush?)GetValue(FillProperty), new Pen(ink, IsMouseOver ? 1.4 : 0.8), box, box.Height / 2, box.Height / 2);
        dc.Pop();
        _text.SetForegroundBrush(ink);
        dc.DrawText(_text, new Point(PadX + 1, _baseline - _text.Baseline));
    }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;   // extending a selection over it
        e.Handled = true;
        if (e.ClickCount == 1) Clicked?.Invoke(this, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
    }
}

/// <summary>Turns web links in a document into bubbles and back.</summary>
public static class LinkShortener
{
    public static IEnumerable<Paragraph> Paragraphs(BlockCollection blocks)
    {
        foreach (var b in blocks)
            switch (b)
            {
                case Paragraph p: yield return p; break;
                case List l: foreach (var li in l.ListItems) foreach (var p in Paragraphs(li.Blocks)) yield return p; break;
                case Section s: foreach (var p in Paragraphs(s.Blocks)) yield return p; break;
                case Table t:
                    foreach (var g in t.RowGroups) foreach (var r in g.Rows) foreach (var c in r.Cells) foreach (var p in Paragraphs(c.Blocks)) yield return p;
                    break;
            }
    }

    private static IEnumerable<Inline> Inlines(InlineCollection inlines)
    {
        foreach (var i in inlines)
            if (i is Span s) { foreach (var x in Inlines(s.Inlines)) yield return x; }
            else yield return i;
    }

    /// <summary>The bubbles in a document (or the part of it from..to).</summary>
    public static List<InlineUIContainer> Chips(FlowDocument doc, TextPointer? from = null, TextPointer? to = null) =>
        [.. Paragraphs(doc.Blocks)
            .Where(p => (from is null || p.ContentEnd.CompareTo(from) >= 0) && (to is null || p.ContentStart.CompareTo(to) <= 0))
            .SelectMany(p => Inlines(p.Inlines)).OfType<InlineUIContainer>()
            .Where(u => Url(u) is not null && (from is null || u.ElementEnd.CompareTo(from) > 0) && (to is null || u.ElementStart.CompareTo(to) < 0))];

    /// <summary>The address a container stands for (from its bubble, or from the copy kept beside it).</summary>
    public static string? Url(InlineUIContainer u) => Embedded.Chip(u)?.Url ?? u.Tag as string;

    /// <summary>
    /// Shortens a paragraph's web links, other than one the caret is in or right next to (it may still be being
    /// typed), blurred ones, and ones formatted in pieces. True when one was left for the caret.
    /// </summary>
    public static bool Shorten(Paragraph p, TextPointer? caret = null)
    {
        var text = new StringBuilder();
        var runs = new List<(Run Run, int At)>();
        foreach (var i in Inlines(p.Inlines))
            switch (i)
            {
                case Run r when DocSerializer.IsBlurred(r): text.Append('•', r.Text.Length); break;
                case Run r: runs.Add((r, text.Length)); text.Append(r.Text); break;
                case LineBreak: text.Append('\n'); break;
                default: text.Append('￼'); break;
            }
        var s = text.ToString();
        if (!s.Contains("://", StringComparison.Ordinal) && !s.Contains("www.", StringComparison.OrdinalIgnoreCase)) return false;
        var left = false;
        foreach (var f in LinkDetector.Find(s).Where(f => f.Kind == LinkKind.Web).Reverse())
        {
            if (LinkChip.Short(f.Text) is null) continue;
            int a = f.Start, b = f.Start + f.Length;
            var over = runs.Where(r => r.At < b && r.At + r.Run.Text.Length > a).Select(r => r).ToList();
            if (over.Count == 0 || over[0].At > a || over.Sum(r => Math.Min(b, r.At + r.Run.Text.Length) - Math.Max(a, r.At)) != f.Length) continue;
            if (over.Any(r => r.Run.Parent != over[0].Run.Parent || !LinkChip.SameLook(r.Run, over[0].Run))) continue;
            var start = over[0].Run.ContentStart.GetPositionAtOffset(a - over[0].At);
            var end = over[^1].Run.ContentStart.GetPositionAtOffset(b - over[^1].At);
            if (start is null || end is null) continue;
            if (caret is not null && caret.CompareTo(start) >= 0 && caret.CompareTo(end) <= 0) { left = true; continue; }
            var like = new Run();
            LinkChip.CopyLook(over[0].Run, like);
            var range = new TextRange(start, end) { Text = "" };
            LinkChip.Wrap(f.Text, like, range.Start);
        }
        return left;
    }

    public static void Shorten(FlowDocument doc)
    {
        foreach (var p in Paragraphs(doc.Blocks).ToList()) Shorten(p);
    }

    /// <summary>A bubble back to its address as text.</summary>
    public static Run? Lengthen(InlineUIContainer u)
    {
        if (Url(u) is not { } url) return null;
        var run = new Run(url, u.ElementStart);
        LinkChip.CopyLook(u, run);
        if (u.Parent is Paragraph p) p.Inlines.Remove(u);
        else if (u.Parent is Span s) s.Inlines.Remove(u);
        return run;
    }
}

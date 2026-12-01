using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace pxdNotepad.Editor;

/// <summary>
/// Checklists. A checklist is an ordinary list with no marker of its own, marked as one; each item knows whether it's
/// checked. Both are properties of the list and its items that count as formatting, so WPF keeps them through typing,
/// splitting, indenting, Undo and Redo. The boxes are drawn by <see cref="CheckLayer"/>, not part of the text.
/// </summary>
public static class Checklist
{
    /// <summary>On a list: it's a checklist (while it has no bullets or numbers).</summary>
    public static readonly DependencyProperty IsProperty = DependencyProperty.RegisterAttached("Is", typeof(int), typeof(Checklist),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>On an item: checked. (It's remembered when the list is turned into bullets and back.)</summary>
    public static readonly DependencyProperty DoneProperty = DependencyProperty.RegisterAttached("Done", typeof(bool), typeof(Checklist),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static bool Is(List? l) => l is { MarkerStyle: TextMarkerStyle.None } && (int)l.GetValue(IsProperty) != 0;
    public static bool Done(ListItem i) => (bool)i.GetValue(DoneProperty);

    /// <summary>Checks or unchecks an item (one Undo step).</summary>
    public static void Set(ListItem i, bool done)
    {
        if (Done(i) == done) return;
        if (done) i.SetValue(DoneProperty, true);
        else i.ClearValue(DoneProperty);
    }

    public static void Make(List l)
    {
        l.MarkerStyle = TextMarkerStyle.None;
        l.SetValue(IsProperty, 1);
    }

    /// <summary>The checklist item a place in the text is in (the innermost one).</summary>
    public static ListItem? At(TextPointer? p)
    {
        for (DependencyObject? e = p?.Parent; e is TextElement t; e = t.Parent)
            if (t is ListItem i) return Is(i.List) ? i : null;
        return null;
    }

    /// <summary>
    /// For other programs: every checklist item becomes a line of its own, with ☐ or ☑ in front when there's more than
    /// one. (WPF would leave the boxes out: they aren't text.)
    /// </summary>
    public static void Flatten(FlowDocument doc)
    {
        var count = 0;
        void Count(BlockCollection blocks)
        {
            foreach (var l in blocks.OfType<List>())
                foreach (var i in l.ListItems)
                {
                    if (Is(l)) count++;
                    Count(i.Blocks);
                }
        }
        Count(doc.Blocks);
        void Lines(List l, int depth, List<Block> into)
        {
            foreach (var i in l.ListItems.ToList())
            {
                var first = true;
                foreach (var b in i.Blocks.ToList())
                {
                    if (b is List inner && Is(inner)) { Lines(inner, depth + 1, into); continue; }
                    i.Blocks.Remove(b);
                    if (first && count > 1 && b is Paragraph p)
                    {
                        var mark = new Run(new string('\t', depth) + (Done(i) ? "☑ " : "☐ "));
                        if (p.Inlines.FirstInline is { } at) p.Inlines.InsertBefore(at, mark);
                        else p.Inlines.Add(mark);
                    }
                    first = false;
                    into.Add(b);
                }
            }
        }
        foreach (var l in doc.Blocks.OfType<List>().Where(Is).ToList())
        {
            var lines = new List<Block>();
            Lines(l, 0, lines);
            foreach (var b in lines) doc.Blocks.InsertBefore(l, b);
            doc.Blocks.Remove(l);
        }
    }
}

/// <summary>Draws the checklist's boxes, and a line through what's checked. Sits over the editor and lets clicks through.</summary>
public sealed class CheckLayer : FrameworkElement
{
    private readonly RichTextBox _rtb;
    private readonly DocIndex _index;
    private readonly List<(ListItem Item, Rect Box)> _boxes = [];
    private bool _queued;
    private ListItem? _hover;

    public CheckLayer(RichTextBox rtb, DocIndex index)
    {
        _rtb = rtb;
        _index = index;
        IsHitTestVisible = false;
        ClipToBounds = true;
        rtb.TextChanged += (_, _) => Queue();
        rtb.SizeChanged += (_, _) => Queue();
        rtb.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Queue()));
        Loaded += (_, _) => Queue();
    }

    /// <summary>The boxes on screen (editor coordinates), after the last draw.</summary>
    public IReadOnlyList<(ListItem Item, Rect Box)> Boxes => _boxes;

    public void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _queued = false;
            InvalidateVisual();
        });
    }

    /// <summary>The item whose box is under a point (with a little room around it).</summary>
    public ListItem? At(Point p)
    {
        foreach (var (item, box) in _boxes)
        {
            var hit = box;
            hit.Inflate(5, 4);
            if (hit.Contains(p)) return item;
        }
        return null;
    }

    /// <summary>The item whose box the mouse is on.</summary>
    public ListItem? Hover
    {
        get => _hover;
        set
        {
            if (_hover == value) return;
            _hover = value;
            InvalidateVisual();
        }
    }

    /// <summary>How many times it has drawn (the self-test checks it settles).</summary>
    public int Renders { get; private set; }

    protected override void OnRender(DrawingContext dc)
    {
        Renders++;
        _boxes.Clear();
        var checks = _index.Checks;   // none in most notes: known without asking the layout anything
        if (checks.Count == 0) return;
        var height = _rtb.ActualHeight;

        // First item that ends at or below the top of the view (binary search, as the other layers do).
        int lo = 0, hi = checks.Count - 1, first = checks.Count;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var r = checks[mid].First.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (r.IsEmpty) return;   // not laid out yet
            if (r.Bottom >= 0) { first = mid; hi = mid - 1; }
            else lo = mid + 1;
        }
        // (the one before can still reach into view: an item can have more than one paragraph)
        var accent = (Brush)FindResource("Accent");
        var edge = new Pen((Brush)FindResource("Dim"), 1.4);
        var lit = new Pen(accent, 1.6);
        var tick = new Pen((Brush)FindResource("AccentText"), 1.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var strike = new Pen((Brush)FindResource("Dim"), 1.2);
        for (var i = Math.Max(0, first - 1); i < checks.Count; i++)
        {
            var (item, para) = checks[i];
            var at = para.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
            if (at.IsEmpty || at.Top > height) break;
            var done = Checklist.Done(item);
            if (done)
                foreach (var b in item.Blocks)
                    if (b is Paragraph p) Through(dc, p, strike, height);

            var font = para.ContentStart.GetInsertionPosition(LogicalDirection.Forward).Parent as TextElement ?? para;
            var size = Math.Clamp(Math.Round(font.FontSize * 0.95), 10, 20);
            // in the middle of the first line's small letters, whatever else is on the line
            var baseline = at.Bottom - Math.Max(0, font.FontFamily.LineSpacing - font.FontFamily.Baseline) * font.FontSize;
            var box = new Rect(Math.Round(at.Left - size - 7), Math.Round(baseline - font.FontSize * 0.36 - size / 2), size, size);
            _boxes.Add((item, box));
            dc.DrawRoundedRectangle(done ? accent : Brushes.Transparent, done ? null : item == _hover ? lit : edge, done ? box : Rect.Inflate(box, -0.7, -0.7), size * 0.24, size * 0.24);
            if (done)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(box.Left + size * 0.24, box.Top + size * 0.53), false, false);
                    c.LineTo(new Point(box.Left + size * 0.43, box.Top + size * 0.71), true, true);
                    c.LineTo(new Point(box.Left + size * 0.77, box.Top + size * 0.31), true, true);
                }
                g.Freeze();
                dc.DrawGeometry(null, tick, g);
                if (item == _hover) dc.DrawRoundedRectangle(null, lit, Rect.Inflate(box, 1.5, 1.5), 4.5, 4.5);
            }
        }
    }

    /// <summary>A line through a checked item's text, which fades a little. Drawn over it: the text itself isn't changed.</summary>
    private void Through(DrawingContext dc, Paragraph p, Pen strike, double height)
    {
        var page = ((SolidColorBrush)FindResource("EditorBg")).Color;
        var veil = new SolidColorBrush(Color.FromArgb(0x73, page.R, page.G, page.B));
        veil.Freeze();
        Through(p.Inlines);

        // piece by piece, so the line is in the middle of big and small words alike
        void Through(InlineCollection inlines)
        {
            foreach (var i in inlines)
                if (i is Span s) Through(s.Inlines);
                else if (i is Run { Text.Length: > 0 } r) Piece(r.ContentStart, r.ContentEnd, r);
                else if (i is InlineUIContainer u) Piece(u.ElementStart, u.ElementEnd, u, line: Embedded.Chip(u) is not null);   // (a picture only fades)
        }

        void Piece(TextPointer from, TextPointer to, Inline font, bool line = true)
        {
            var start = from;
            for (var n = 0; n < 2000; n++)
            {
                var next = start.GetLineStartPosition(1);
                var last = next is null || next.CompareTo(to) >= 0;
                var a = start.GetCharacterRect(LogicalDirection.Forward);
                if (a.IsEmpty || a.Top > height) return;
                var b = (last ? to : next!).GetCharacterRect(LogicalDirection.Backward);
                if (!b.IsEmpty && a.Bottom >= 0 && b.Right - a.Left > 0.5)
                {
                    dc.DrawRectangle(veil, null, new Rect(new Point(a.Left, Math.Min(a.Top, b.Top)), new Point(b.Right, a.Bottom)));
                    var y = Math.Round(a.Bottom - (Math.Max(0, font.FontFamily.LineSpacing - font.FontFamily.Baseline) + 0.29) * font.FontSize) + 0.5;
                    if (line) dc.DrawLine(strike, new Point(a.Left, y), new Point(b.Right, y));
                }
                if (last) return;
                start = next!;
            }
        }
    }
}

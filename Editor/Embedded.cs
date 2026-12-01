using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace pxdNotepad.Editor;

/// <summary>A picture's place in a note: which one, and how wide it's shown (kept current by its ImageBox).</summary>
public sealed class ImageKeep(string id)
{
    public string Id { get; } = id;
    public double Width { get; set; }
}

/// <summary>
/// The things in a note that aren't text: pictures, date lines, shortened links. When one is deleted and that's undone,
/// WPF brings back its container with an empty Grid in it instead of the thing itself. So what it is, is also kept in
/// the container's Tag (which does come back): it's saved from there, and drawn again inside that Grid. (Putting it
/// back as the container's own child would be an edit, and would wipe what can be redone.)
/// </summary>
public static class Embedded
{
    public static InlineUIContainer Image(ImageBox box, TextPointer? at = null)
    {
        var c = at is null ? new InlineUIContainer(box) : new InlineUIContainer(box, at);
        c.BaselineAlignment = BaselineAlignment.Bottom;
        c.Tag = box.Keep;
        return c;
    }

    public static BlockUIContainer Divider(DateOnly day) => new(new DateDivider(day)) { Tag = day };

    /// <summary>The thing itself: the container's child, or drawn again in what WPF left there.</summary>
    private static T? In<T>(UIElement? child) where T : UIElement =>
        child as T ?? (child is Grid and not ImageBox and not DateDivider ? ((Grid)child).Children.OfType<T>().FirstOrDefault() : null);

    public static LinkChip? Chip(InlineUIContainer u) => In<LinkChip>(u.Child);
    public static ImageBox? ImageIn(InlineUIContainer u) => In<ImageBox>(u.Child);

    public static DateOnly? DateOf(BlockUIContainer u) => In<DateDivider>(u.Child)?.Date ?? u.Tag as DateOnly?;

    /// <summary>The container an element is in (the child itself, or inside what WPF left there).</summary>
    public static InlineUIContainer? ContainerOf(FrameworkElement e) =>
        e.Parent as InlineUIContainer ?? (e.Parent as FrameworkElement)?.Parent as InlineUIContainer;

    /// <summary>After an undo or redo: draws again what WPF left empty. Not an edit to the note.</summary>
    public static int Repair(FlowDocument doc)
    {
        var n = 0;
        void Fill(UIElement? child, Func<UIElement?> make)
        {
            if (child is not Grid { Children.Count: 0 } g || child is ImageBox or DateDivider || make() is not { } e) return;
            g.Children.Add(e);
            n++;
        }
        void Inlines(InlineCollection inlines)
        {
            foreach (var i in inlines)
                if (i is Span s) Inlines(s.Inlines);
                else if (i is InlineUIContainer u)
                    Fill(u.Child, () => u.Tag switch { string url => new LinkChip(url), ImageKeep k => new ImageBox(k), _ => null });
        }
        void Blocks(BlockCollection blocks)
        {
            foreach (var b in blocks)
                switch (b)
                {
                    case Paragraph p: Inlines(p.Inlines); break;
                    case List l: foreach (var li in l.ListItems) Blocks(li.Blocks); break;
                    case Section s: Blocks(s.Blocks); break;
                    case Table t: foreach (var g in t.RowGroups) foreach (var r in g.Rows) foreach (var c in r.Cells) Blocks(c.Blocks); break;
                    case BlockUIContainer u: Fill(u.Child, () => u.Tag is DateOnly d ? new DateDivider(d) : null); break;
                }
        }
        Blocks(doc.Blocks);
        return n;
    }
}

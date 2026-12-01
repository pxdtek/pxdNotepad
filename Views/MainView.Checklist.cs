using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using pxdNotepad.Editor;

namespace pxdNotepad.Views;

/// <summary>Checklists: the toolbar button, ticking items off, and what Enter does in one.</summary>
public partial class MainView
{
    public CheckLayer Checks { get; private set; } = null!;

    /// <summary>The paragraphs the selection touches (the caret's, with nothing selected).</summary>
    private List<Paragraph> SelectedParagraphs()
    {
        var (from, to) = (Editor.Selection.Start, Editor.Selection.End);
        var list = Index.Paragraphs.Where(p => p.ContentEnd.CompareTo(from) >= 0 && p.ContentStart.CompareTo(to) <= 0).ToList();
        // a selection that only reaches the very start of the next line doesn't mean that line
        if (list.Count > 1 && !Editor.Selection.IsEmpty && to.GetInsertionPosition(LogicalDirection.Forward).CompareTo(list[^1].ContentStart.GetInsertionPosition(LogicalDirection.Forward)) <= 0)
            list.RemoveAt(list.Count - 1);
        return list;
    }

    private List<ListItem> SelectedChecks() => [.. SelectedParagraphs().Select(p => Checklist.At(p.ContentStart)).OfType<ListItem>().Distinct()];

    private static List? ListOf(Paragraph p) => (p.Parent as ListItem)?.List;

    /// <summary>The selected lines become a checklist; when they all are one already, they go back to plain lines.</summary>
    public void ToggleChecklist()
    {
        if (Editor.IsReadOnly || _file is not null || _openId is null) return;
        Index.Invalidate();
        var paras = SelectedParagraphs();
        if (paras.Count == 0) return;
        var (from, to) = (Editor.Selection.Start, Editor.Selection.End);
        Editor.BeginChange();
        try
        {
            if (paras.All(p => Checklist.Is(ListOf(p)))) FromChecklist(paras);
            else ToChecklist(paras);
            Editor.Selection.Select(from, to);
        }
        finally
        {
            Editor.EndChange();
        }
        Index.Invalidate();
        MarkDirty();
        Checks.Queue();
        UpdateToolbar();
    }

    private void ToChecklist(List<Paragraph> paras)
    {
        // lines that aren't in a list, in runs that follow each other: WPF makes each run a list
        for (var i = 0; i < paras.Count;)
        {
            if (paras[i].Parent is ListItem) { i++; continue; }
            var n = i;
            while (n + 1 < paras.Count && paras[n + 1].Parent is not ListItem && ReferenceEquals(paras[n].NextBlock, paras[n + 1])) n++;
            AsList(paras[i], paras[n]);
            i = n + 1;
        }
        foreach (var l in paras.Select(ListOf).OfType<List>().Distinct()) Checklist.Make(l);
    }

    /// <summary>Makes lines that follow each other a (bulleted) list.</summary>
    private void AsList(Paragraph first, Paragraph last)
    {
        Editor.Selection.Select(first.ContentStart, last.ContentEnd);
        EditingCommands.ToggleBullets.Execute(null, Editor);
    }

    private void FromChecklist(List<Paragraph> paras)
    {
        // WPF takes lines out of a bulleted list, splitting what's left: so the lists are bulleted while it does, and
        // what's left of them (the mark goes along when one's split) goes back to being a checklist.
        foreach (var l in paras.Select(ListOf).OfType<List>().Distinct().ToList())
        {
            l.SetValue(Checklist.IsProperty, 2);
            l.MarkerStyle = TextMarkerStyle.Disc;
        }
        for (var guard = 0; guard < 40 && paras.Any(p => ListOf(p) is { } l && (int)l.GetValue(Checklist.IsProperty) == 2); guard++)
        {
            var p = paras.First(p => ListOf(p) is { } l && (int)l.GetValue(Checklist.IsProperty) == 2);
            var run = paras.Where(x => ReferenceEquals(ListOf(x), ListOf(p))).ToList();
            Editor.Selection.Select(run[0].ContentStart, run[^1].ContentEnd);
            EditingCommands.ToggleBullets.Execute(null, Editor);
        }
        void Back(BlockCollection blocks)
        {
            foreach (var b in blocks.ToList())
                if (b is List l)
                {
                    if ((int)l.GetValue(Checklist.IsProperty) == 2) Checklist.Make(l);
                    foreach (var i in l.ListItems) Back(i.Blocks);
                }
                else if (b is Section s) Back(s.Blocks);
        }
        Back(Editor.Document.Blocks);
    }

    /// <summary>Ticks an item off, or back on.</summary>
    public void Tick(ListItem item)
    {
        if (Editor.IsReadOnly) return;
        Checklist.Set(item, !Checklist.Done(item));
        Checks.Queue();
    }

    /// <summary>Ctrl+Enter: the caret's item, or every selected one (all checked: unchecks them). False outside a checklist.</summary>
    public bool TickSelected()
    {
        var items = SelectedChecks();
        if (items.Count == 0 || Editor.IsReadOnly) return false;
        TickAll(items, items.Any(i => !Checklist.Done(i)));
        return true;
    }

    private void TickAll(IEnumerable<ListItem> items, bool done)
    {
        Editor.BeginChange();
        try { foreach (var i in items) Checklist.Set(i, done); }
        finally { Editor.EndChange(); }
        Checks.Queue();
    }

    /// <summary>Enter in a checklist: the new item isn't checked, even after one that is. False: not in one.</summary>
    public bool EnterInChecklist()
    {
        if (Editor.IsReadOnly || Checklist.At(Editor.Selection.Start) is not { } item || !Checklist.Done(item)) return false;
        // an empty item: Enter ends the list, as in any other
        if (Editor.Selection.Start.Paragraph is not { } p || Editor.Selection.IsEmpty && new TextRange(p.ContentStart, p.ContentEnd).IsEmpty && !HasEmbedded(new TextRange(p.ContentStart, p.ContentEnd))) return false;
        Editor.BeginChange();
        try
        {
            if (!Editor.Selection.IsEmpty) Editor.Selection.Text = "";
            var at = Editor.CaretPosition;
            var atStart = at.CompareTo(item.ContentStart.GetInsertionPosition(LogicalDirection.Forward)) <= 0 && !new TextRange(p.ContentStart, p.ContentEnd).IsEmpty;
            var before = item.List.ListItems.Count;
            Editor.CaretPosition = at.InsertParagraphBreak();
            if (Checklist.At(Editor.CaretPosition) is { } now && now.List.ListItems.Count > before)
            {
                // at the very start of an item it's the empty line above that's new
                if (atStart && now.PreviousListItem is { } above) Checklist.Set(above, false);
                else Checklist.Set(now, false);
            }
        }
        finally
        {
            Editor.EndChange();
        }
        return true;
    }

    /// <summary>
    /// Lines just pasted that were a list where they came from are one here too. Pasted into a list they're that list's
    /// items, and a checklist's know which are checked. Part of a single item is just text. The first line counts only
    /// when it was pasted on an empty one (otherwise it's the end of what was there).
    /// </summary>
    private void PasteLists(List<DocSerializer.FragmentLine> from, List<Paragraph?> lines, bool onEmpty)
    {
        for (var i = onEmpty ? 0 : 1; i < lines.Count; i++)
            if (lines[i]?.Parent is ListItem li && Checklist.Is(li.List)) Checklist.Set(li, from[i].Kind == "check" && from[i].Done);
        if (from.Count(f => f.List > 0) < 2) return;
        for (var i = onEmpty ? 0 : 1; i < lines.Count;)
        {
            if (from[i].List == 0 || lines[i] is not { } first || first.Parent is ListItem) { i++; continue; }
            var n = i;
            while (n + 1 < lines.Count && from[n + 1].List == from[i].List && lines[n + 1] is { } next && ReferenceEquals(lines[n]!.NextBlock, next)) n++;
            AsList(first, lines[n]!);
            if (ListOf(first) is { } list)
            {
                DocSerializer.SetKind(list, from[i].Kind);
                if (from[i].Kind == "check")
                    for (var k = i; k <= n; k++)
                        if (lines[k]!.Parent is ListItem li) Checklist.Set(li, from[k].Done);
            }
            i = n + 1;
        }
    }

    /// <summary>For the right-click menu: everything in the caret's checklist at once.</summary>
    private void AddCheckItems(ContextMenu m)
    {
        if (Editor.IsReadOnly || Checklist.At(Editor.CaretPosition) is not { } at) return;
        var list = at.List;
        while ((list.Parent as ListItem)?.List is { } outer && Checklist.Is(outer)) list = outer;
        var all = new List<ListItem>();
        void Walk(List l)
        {
            foreach (var i in l.ListItems)
            {
                if (Checklist.Is(l)) all.Add(i);
                foreach (var inner in i.Blocks.OfType<List>()) Walk(inner);
            }
        }
        Walk(list);
        m.Items.Add(new Separator());
        void Item(string text, string keys, bool enabled, Action a)
        {
            var i = new MenuItem { Header = text, InputGestureText = keys, IsEnabled = enabled };
            i.Click += (_, _) => a();
            m.Items.Add(i);
        }
        Item(Checklist.Done(at) ? "Uncheck" : "Check", "Ctrl+Enter", true, () => Tick(at));
        Item("Check all", "", all.Any(i => !Checklist.Done(i)), () => TickAll(all, true));
        Item("Uncheck all", "", all.Any(Checklist.Done), () => TickAll(all, false));
    }
}

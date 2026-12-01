using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using pxdNotepad.Editor;

namespace pxdNotepad.Views;

/// <summary>Web links shown short in a bubble (Settings → Text), as notes open and as links are typed or pasted.</summary>
public partial class MainView
{
    private readonly DispatcherTimer _shortenLater = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly HashSet<Paragraph> _linkEdits = [];
    private bool _linkScan;

    private bool ShortLinks => _settings.ShortLinks && _file is null;

    private void SetupShortLinks()
    {
        _shortenLater.Tick += (_, _) => { _shortenLater.Stop(); ShortenTyped(); };
        Editor.TextChanged += (_, e) =>
        {
            // Pictures, date lines and bubbles brought back by Undo or Redo come back undrawn.
            if (e.UndoAction is UndoAction.Undo or UndoAction.Redo) Embedded.Repair(Editor.Document);
            // Undo and redo put things back as they were: shortening again there would wipe what can be redone.
            if (_loading || !ShortLinks || e.UndoAction is UndoAction.Undo or UndoAction.Redo) return;
            if (e.Changes.Any(c => c.AddedLength > 12)) _linkScan = true;   // pasted: anywhere
            var p = Editor.CaretPosition.Paragraph;
            if (p is not null) _linkEdits.Add(p);
            if (p?.PreviousBlock is Paragraph before) _linkEdits.Add(before);   // Enter was pressed after it
            LinksLater();
        };
        Editor.SelectionChanged += (_, _) => { if (_linkEdits.Count > 0 || _linkScan) LinksLater(); };
        Editor.LostKeyboardFocus += (_, _) => { if (_linkEdits.Count > 0 || _linkScan) LinksLater(); };
        LinkChip.Clicked += (chip, edit) =>
        {
            if (!IsInEditor(chip)) return;
            if (edit) EditChip(chip); else OpenLink(chip.Link);
        };
    }

    private void LinksLater()
    {
        _shortenLater.Stop();
        _shortenLater.Start();
    }

    /// <summary>Shortens the links just typed or pasted, once the caret has moved off them.</summary>
    internal void ShortenTyped()
    {
        if (!ShortLinks || Editor.IsReadOnly) { _linkEdits.Clear(); _linkScan = false; return; }
        if (!Editor.Selection.IsEmpty) return;   // something's being selected: when that's over
        var caret = Editor.CaretPosition;
        var paras = _linkScan ? LinkShortener.Paragraphs(Editor.Document.Blocks).ToList() : [.. _linkEdits.Where(p => p.ContentStart.IsInSameDocument(Editor.Document.ContentStart))];
        _linkEdits.Clear();
        _linkScan = false;
        Quietly(() =>
        {
            foreach (var p in paras)
                if (LinkShortener.Shorten(p, caret)) _linkEdits.Add(p);
        });
    }

    /// <summary>A change to how the note is shown, not to what it says: nothing to save.</summary>
    private void Quietly(Action a)
    {
        var was = _loading;
        _loading = true;
        Editor.BeginChange();
        try { a(); }
        finally
        {
            Editor.EndChange();
            _loading = was;
        }
        Index.Invalidate();
    }

    /// <summary>Ctrl+click or "Edit link": the whole address, to change, until the caret moves off it.</summary>
    internal void EditChip(LinkChip chip)
    {
        if (Editor.IsReadOnly || LinkShortener.Chips(Editor.Document).FirstOrDefault(u => Embedded.Chip(u) == chip) is not { } u) return;
        Run? run = null;
        Quietly(() => run = LinkShortener.Lengthen(u));
        if (run is null) return;
        Editor.Focus();
        Editor.CaretPosition = run.ContentEnd;
        if (Editor.CaretPosition.Paragraph is { } p) _linkEdits.Add(p);
    }

    /// <summary>Settings: shorten links from now on, or show them whole (in every tab of the open note).</summary>
    public void SetShortLinks(bool on)
    {
        if (_settings.ShortLinks == on) return;
        _settings.ShortLinks = on;
        _settings.Save();
        ReopenCurrent();
    }

    /// <summary>Back to text wherever a bubble is in this range (before a format that has to be on the text itself).</summary>
    /// <summary>Formatting the selection: links in it are text while it's done, so it reaches them too.</summary>
    private void LengthenSelection()
    {
        if (Editor.IsReadOnly || Editor.Selection.IsEmpty) return;
        var range = new TextRange(Editor.Selection.Start, Editor.Selection.End);
        var whole = LengthenIn(range);
        if (whole != range) Editor.Selection.Select(whole.Start, whole.End);
    }

    private TextRange LengthenIn(TextRange range)
    {
        var chips = LinkShortener.Chips(Editor.Document, range.Start, range.End);
        if (chips.Count == 0) return range;
        var runs = new List<Run>();
        Quietly(() => { foreach (var u in chips) if (LinkShortener.Lengthen(u) is { } r) runs.Add(r); });
        // The range's ends may have slid past an address put in right at them: every one of them is in it.
        var start = range.Start;
        var end = range.End;
        foreach (var r in runs)
        {
            if (r.ContentStart.CompareTo(start) < 0) start = r.ContentStart;
            if (r.ContentEnd.CompareTo(end) > 0) end = r.ContentEnd;
        }
        _linkScan = true;   // the ones that aren't blurred become bubbles again
        LinksLater();
        return new TextRange(start, end);
    }
}

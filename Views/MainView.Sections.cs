using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using pxdNotepad.Data;

namespace pxdNotepad.Views;

/// <summary>
/// The sidebar's top row: the section tabs on the left and the buttons on the right when both fit, else the tabs on
/// their own row(s) with the buttons under them.
/// </summary>
public sealed class SideHeader : Panel
{
    private bool _stacked;

    protected override Size MeasureOverride(Size available)
    {
        if (InternalChildren.Count < 2) return default;
        var (tabs, buttons) = (InternalChildren[0], InternalChildren[1]);
        tabs.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        buttons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _stacked = tabs.DesiredSize.Width + buttons.DesiredSize.Width > available.Width;
        if (_stacked) tabs.Measure(new Size(available.Width, double.PositiveInfinity));   // wraps when even a row of its own is too short
        return _stacked
            ? new Size(Math.Min(available.Width, Math.Max(tabs.DesiredSize.Width, buttons.DesiredSize.Width)), tabs.DesiredSize.Height + buttons.DesiredSize.Height)
            : new Size(tabs.DesiredSize.Width + buttons.DesiredSize.Width, Math.Max(tabs.DesiredSize.Height, buttons.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (InternalChildren.Count < 2) return size;
        var (tabs, buttons) = (InternalChildren[0], InternalChildren[1]);
        var bw = Math.Min(buttons.DesiredSize.Width, size.Width);
        if (_stacked)
        {
            tabs.Arrange(new Rect(0, 0, size.Width, tabs.DesiredSize.Height));
            buttons.Arrange(new Rect(size.Width - bw, tabs.DesiredSize.Height, bw, buttons.DesiredSize.Height));
        }
        else
        {
            tabs.Arrange(new Rect(0, (size.Height - tabs.DesiredSize.Height) / 2, Math.Max(0, size.Width - bw), tabs.DesiredSize.Height));
            buttons.Arrange(new Rect(size.Width - bw, (size.Height - buttons.DesiredSize.Height) / 2, bw, buttons.DesiredSize.Height));
        }
        return size;
    }
}

/// <summary>
/// Sections: tabs above the notes list (say Work and Personal), each with its own folders, notes, Trash and search.
/// </summary>
public partial class MainView
{
    private string? _section;
    private List<Section> _sections = [];
    private Dictionary<string, Category> _cats = [];
    private HashSet<string> _known = [];

    /// <summary>The section shown: its top folder's id, or null for the first one.</summary>
    public string? CurrentSection => _section;
    public IReadOnlyList<Section> Sections => _sections;

    private static string SectionKey(string? section) => section ?? "main";
    private string SectionName(string? id) => _sections.FirstOrDefault(s => s.Id == id)?.Name ?? NoteStore.MainName;

    private void LoadSections()
    {
        _cats = _store.Categories().ToDictionary(c => c.Id);
        _known = [.. _cats.Keys];
        _sections = _store.Sections();
        // gone (turned back into a folder, here or on another PC): what was in it is in the first section now
        if (_section is not null && _sections.All(s => s.Id != _section)) _section = null;
        _settings.Section = _section;
        WearSection();
    }

    /// <summary>The window in the color of the section shown.</summary>
    private void WearSection()
    {
        if (App.SetAccent(SectionColors.Worn(_section, _sections))) { Blur?.InvalidateVisual(); Checks?.InvalidateVisual(); }   // (they draw with the color themselves)
    }

    /// <summary>The section a folder is in (null: the first one).</summary>
    private string? SectionOf(string? cat)
    {
        for (var depth = 0; cat is not null && depth < 60 && _cats.TryGetValue(cat, out var c); depth++, cat = c.Parent)
            if (NoteStore.IsSection(c, _known)) return c.Id;
        return null;
    }

    /// <summary>Where a folder is, for people: "Projects › Q4", with the section in front when it isn't the one shown.</summary>
    private string FolderPath(string? cat)
    {
        var section = SectionOf(cat);
        var parts = new List<string>();
        for (var depth = 0; cat is not null && cat != section && depth < 60 && _cats.TryGetValue(cat, out var c); depth++, cat = c.Parent)
            parts.Insert(0, c.Name);
        if (section != _section) parts.Insert(0, SectionName(section));
        return parts.Count == 0 ? "Top level" : string.Join(" › ", parts);
    }

    /// <summary>What a search covers: this section, or everything outside it; null when there's only one section.</summary>
    private SearchScope? Scope(bool elsewhere)
    {
        if (_sections.Count < 2) return null;
        // The first section is "in none of the others" (notes with no folder, or whose folder is gone, are there too).
        var ids = _cats.Keys.Where(c => _section is null ? SectionOf(c) is not null : SectionOf(c) == _section).ToList();
        return new SearchScope(ids, Except: elsewhere != (_section is null));
    }

    /// <summary>Shows a section, with the note last open there.</summary>
    public void ShowSection(string? id)
    {
        if (id == _section || _sections.All(s => s.Id != id)) return;
        if (_file is null) { RememberSpot(); SaveNow(); }
        LeaveSection();
        _section = id;
        BuildTree();
        if (_file is null)   // an open text file stays open: it isn't in any section
        {
            if (_settings.SectionNotes.TryGetValue(SectionKey(id), out var last) && _store.Load(last) is { Trashed: false } n && SectionOf(n.Cat) == id)
                OpenNote(last, []);
            else
            {
                CloseNote();
                _settings.LastNote = null;
            }
        }
        _allSections = false;
        if (SearchText.Length > 0) RunSearch();
        _settings.Save();
    }

    /// <summary>Keeps which folders are closed and which note is open in the section being left.</summary>
    private void LeaveSection()
    {
        _settings.Collapsed = CollapsedNow();
        if (_openId is not null && _store.Load(_openId) is { Trashed: false } n && SectionOf(n.Cat) == _section)
            _settings.SectionNotes[SectionKey(_section)] = _openId;
        _selected = null;
    }

    /// <summary>A note about to open is in another section (a search result, a restart): that section comes up.</summary>
    private void ShowSectionOf(string? cat)
    {
        if (_building) return;
        var s = SectionOf(cat);
        if (s == _section) return;
        LeaveSection();
        _section = s;
        BuildTree();
    }

    /// <summary>Closed folders: as shown in this section's tree, and as they were in the others.</summary>
    private List<string> CollapsedNow()
    {
        if (_roots.Count == 0) return _settings.Collapsed;
        var rows = _roots.SelectMany(r => r.Walk()).Where(n => n.Kind != NodeKind.Note).ToList();
        var here = rows.Select(n => n.Id).ToHashSet();
        return [.. rows.Where(n => !n.IsExpanded).Select(n => n.Id), .. _settings.Collapsed.Where(id => !here.Contains(id) && _cats.ContainsKey(id)).Distinct()];
    }

    // ── the tabs ──

    private readonly List<ToggleButton> _sectionTabs = [];
    private string _sectionTabsKey = "";

    private void BuildSectionTabs()
    {
        var key = string.Join('\n', _sections.Select(s => SectionKey(s.Id) + "\t" + s.Name));
        if (key != _sectionTabsKey)   // only when they changed: a rebuilt tab would miss the second half of a double-click
        {
            _sectionTabsKey = key;
            SectionTabs.Children.Clear();
            _sectionTabs.Clear();
            foreach (var s in _sections)
            {
                var label = new TextBlock { Text = s.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 130 };
                // its color, under the name whether it's shown or not
                var line = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
                var face = new Grid { Height = 26, Children = { label, line } };
                var b = new ToggleButton { Content = face, Tag = s.Id, Height = 28, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 1, 2, 1), AllowDrop = true, ToolTip = s.Name + "\nDouble-click to rename · right-click for its color and more\nDrop a note or folder here to move it to this section" };
                ToolTipService.SetInitialShowDelay(b, 900);
                b.SetResourceReference(StyleProperty, "ToolToggle");
                b.Click += (_, _) => { ShowSection(s.Id); MarkSectionTab(); };
                b.MouseDoubleClick += (_, e) => { RenameSection(s.Id); e.Handled = true; };
                b.ContextMenuOpening += (_, _) => b.ContextMenu = SectionMenu(_sections.FirstOrDefault(x => x.Id == s.Id) ?? s);
                b.ContextMenu = new ContextMenu();
                b.DragOver += (_, e) =>
                {
                    e.Effects = Dragged(e) is { Kind: not NodeKind.Trash } ? DragDropEffects.Move : DragDropEffects.None;
                    e.Handled = true;
                };
                b.Drop += (_, e) =>
                {
                    if (Dragged(e) is { Kind: not NodeKind.Trash } d) MoveToSection(d, s.Id);
                    e.Handled = true;
                };
                _sectionTabs.Add(b);
                SectionTabs.Children.Add(b);
            }
            var add = new Button { Content = "+", FontSize = 15, MinWidth = 20, Height = 28, Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(0, 1, 2, 1), ToolTip = "New section: a separate set of folders and notes (say, Personal)" };
            add.SetResourceReference(StyleProperty, "ToolButton");
            add.SetResourceReference(ForegroundProperty, "Dim");
            add.Click += (_, _) => NewSection();
            SectionTabs.Children.Add(add);
        }
        MarkSectionTab();
    }

    private void MarkSectionTab()
    {
        foreach (var b in _sectionTabs)
        {
            b.IsChecked = (string?)b.Tag == _section;
            var face = (Grid)b.Content;
            ((TextBlock)face.Children[0]).SetResourceReference(TextBlock.ForegroundProperty, b.IsChecked == true ? "Text" : "Dim");
            var line = (Border)face.Children[1];
            line.Background = SectionColors.Worn((string?)b.Tag, _sections) is { } hex ? SectionColors.Brush(hex, App.Theme) : null;
            line.Opacity = b.IsChecked == true ? 1 : 0.7;
        }
    }

    /// <summary>A section's colors to pick from, with the one it has checked.</summary>
    internal MenuItem ColorMenu(Section s)
    {
        var menu = new MenuItem { Header = "Color" };
        static Border Swatch(Brush fill) => new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = fill };
        var has = s.Color;
        foreach (var (name, hex) in SectionColors.Palette)
        {
            var i = new MenuItem { Header = name, Icon = Swatch(SectionColors.Brush(hex, App.Theme)), IsChecked = hex.Equals(has, StringComparison.OrdinalIgnoreCase) };
            i.Click += (_, _) => SetSectionColor(s.Id, hex);
            menu.Items.Add(i);
        }
        menu.Items.Add(new Separator());
        var own = has.Length > 0 && SectionColors.Palette.All(p => !p.Hex.Equals(has, StringComparison.OrdinalIgnoreCase));
        var custom = new MenuItem { Header = "Other…", IsChecked = own };
        if (own) custom.Icon = Swatch(SectionColors.Brush(has, App.Theme));
        custom.Click += (_, _) =>
        {
            ColorPicker.TryHex(SectionColors.Of(s, _sections), out var start);
            UIElement at = _sectionTabs.FirstOrDefault(b => (string?)b.Tag == s.Id) is { } tab ? tab : SectionTabs;
            // once the menu has closed, or the picker would close with it
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => ColorPicker.Open(at, start, c => SetSectionColor(s.Id, Hex(c))));
        };
        menu.Items.Add(custom);
        var auto = new MenuItem { Header = "Automatic", IsChecked = has.Length == 0 };
        auto.Click += (_, _) => SetSectionColor(s.Id, "");
        menu.Items.Add(auto);
        return menu;
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public void SetSectionColor(string? id, string hex)
    {
        _store.SetSectionColor(id, hex);
        BuildTree();
    }

    internal ContextMenu SectionMenu(Section s)
    {
        var m = new ContextMenu();
        void Item(string text, Action a, bool enabled = true)
        {
            var i = new MenuItem { Header = text, IsEnabled = enabled };
            i.Click += (_, _) => a();
            m.Items.Add(i);
        }
        var at = _sections.FindIndex(x => x.Id == s.Id);
        Item("Rename…", () => RenameSection(s.Id));
        m.Items.Add(ColorMenu(s));
        Item("Move left", () => MoveSectionTab(s.Id, -1), at > 0);
        Item("Move right", () => MoveSectionTab(s.Id, 1), at < _sections.Count - 1);
        m.Items.Add(new Separator());
        Item("New section…", NewSection);
        if (s.Id is { } id) Item("Turn back into a folder…", () =>
        {
            if (Dialogs.Confirm(Owner, "Turn section into a folder", $"Turn the section \"{s.Name}\" back into a folder? Nothing is deleted: it becomes the folder \"{s.Name}\" in \"{SectionName(null)}\", with everything in it.", "Turn into a folder"))
                SectionToFolder(id);
        });
        return m;
    }

    private void NewSection()
    {
        if (Dialogs.Prompt(Owner, "New section", "Name the new section (it gets its own folders, notes and Trash):", "", "Create") is { } name) AddSection(name);
    }

    public string AddSection(string name)
    {
        var id = _store.AddSection(name);
        GiveColor(id);
        LoadSections();
        ShowSection(id);
        return id;
    }

    /// <summary>A new section gets a color none of the others has (one that was a section before keeps the one it had).</summary>
    private void GiveColor(string id)
    {
        var all = _store.Sections();
        if (all.FirstOrDefault(s => s.Id == id) is { Color: "" }) _store.SetSectionColor(id, SectionColors.Next(id, all));
    }

    private void RenameSection(string? id)
    {
        var was = SectionName(id);
        if (Dialogs.Prompt(Owner, "Rename section", "Section name:", was, "Rename") is { } name && name != was) RenameSectionTo(id, name);
    }

    public void RenameSectionTo(string? id, string name)
    {
        _store.RenameSection(id, name);
        BuildTree();
        UpdateMeta();
    }

    public void MoveSectionTab(string? id, int by)
    {
        _store.MoveSection(id, by);
        BuildTree();
    }

    public void SectionToFolder(string id)
    {
        SaveNow();
        if (_section == id) LeaveSection();
        _store.SetSection(id, false);
        _settings.SectionNotes.Remove(id);
        BuildTree();   // (back to the first section, if this was the one shown)
        UpdateMeta();
    }

    /// <summary>A folder becomes a section of its own, with everything in it, and comes up.</summary>
    public void FolderToSection(string id)
    {
        SaveNow();
        _store.SetSection(id, true);
        GiveColor(id);
        LoadSections();
        // the open note goes along when it's in there
        if (_openId is not null && SectionOf(_store.Load(_openId)?.Cat) == id) _settings.SectionNotes[id] = _openId;
        ShowSection(id);
        UpdateMeta();
    }

    /// <summary>Moves a note or a whole folder to the top level of a section (staying in the section shown).</summary>
    internal void MoveToSection(SideNode n, string? section)
    {
        MoveTo(n, null, section);
        // the open note went with it: this section shows no note rather than one that isn't here
        if (section != _section && _openId is not null && _file is null && SectionOf(_store.Load(_openId)?.Cat) != _section)
        {
            _settings.SectionNotes[SectionKey(section)] = _openId;
            CloseNote();
            _settings.LastNote = null;
        }
        SaveState.Text = section == _section ? "" : $"Moved to {SectionName(section)}";
    }
}

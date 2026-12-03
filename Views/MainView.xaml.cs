using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using pxdNotepad.Data;
using pxdNotepad.Editor;
using pxdNotepad.Images;
using pxdNotepad.Sync;

namespace pxdNotepad.Views;

/// <summary>The window's content: the folder/note tree on the left, the editor on the right. Search lives in the
/// title bar (<see cref="SearchBar"/>, placed there by MainWindow).</summary>
public partial class MainView : UserControl
{
    private readonly NoteStore _store;
    private readonly ImageStore _images;
    private readonly TagStore _tags;
    private Dictionary<string, Tag> _tagById = [];
    private readonly SearchEngine _search;
    private readonly AppSettings _settings;
    private readonly ObservableCollection<SideNode> _roots = [];
    private readonly Dictionary<string, SideNode> _folders = [];
    private readonly Dictionary<string, SideNode> _notes = [];
    private SideNode? _trash;
    private Point _dragStart;

    public SyncService? Sync { get; set; }
    /// <summary>Raised when the sidebar or focus mode changes (MainWindow resizes its title bar).</summary>
    public event Action? LayoutModeChanged;

    public MainView(NoteStore store, AppSettings settings, string? dbPath = null)
    {
        Marks.Mark("view: before");
        InitializeComponent();
        Marks.Mark("view: its XAML");
        _store = store;
        _settings = settings;
        _images = new ImageStore(store.Connection);
        _tags = new TagStore(store.Connection);
        _tags.Changed += () => Sync?.Kick(TimeSpan.FromSeconds(4));
        ImageBox.Store = _images;
        _search = new SearchEngine(dbPath);
        Marks.Mark("view: stores + search");
        _images.Changed += () => Sync?.Kick(TimeSpan.FromSeconds(4));
        _store.Changed += () => Sync?.Kick(TimeSpan.FromSeconds(4));

        SideCol.Width = new GridLength(Math.Clamp(settings.SideWidth, 170, MaxSide));
        // the list's edge: lights up under the mouse, saves its width when let go, double-click for the usual width
        SideSplitter.MouseEnter += (_, _) => { SplitLine.Width = 3; SplitLine.Margin = new Thickness(-1, 0, -1, 0); SplitLine.SetResourceReference(Border.BackgroundProperty, "Accent"); };
        SideSplitter.MouseLeave += (_, _) => { if (!SideSplitter.IsDragging) SplitEdgeNormal(); };
        SideSplitter.DragCompleted += (_, _) =>
        {
            if (!SideSplitter.IsMouseOver) SplitEdgeNormal();
            if (SideCol.ActualWidth > MaxSide) SideCol.Width = new GridLength(MaxSide);
            _settings.SideWidth = SideCol.ActualWidth;
            _settings.Save();
        };
        SideSplitter.MouseDoubleClick += (_, e) =>
        {
            SideCol.Width = new GridLength(UsualSide);
            _settings.SideWidth = UsualSide;
            _settings.Save();
            e.Handled = true;
        };
        NewNoteButton.Content = MarkupWindow.Glyph("M4,2 L9.5,2 L12.5,5 L12.5,14 L4,14 Z M8.25,7 L8.25,12 M5.75,9.5 L10.75,9.5");
        NewFolderButton.Content = MarkupWindow.Glyph("M1.5,4 L1.5,13 L14.5,13 L14.5,5.5 L7.5,5.5 L6,3.5 L1.5,3.5 Z M8,7.3 L8,11.3 M6,9.3 L10,9.3");
        TagsButton.Content = MarkupWindow.Glyph("M1.5,2.5 L1.5,7.8 L8.7,15 L15,8.7 L7.8,1.5 L2.5,1.5 Z M5,4.3 A0.8,0.8 0 1 1 4.99,4.3 Z");
        TagsButton.Click += (_, _) => OpenTags();
        _saveExpanded.Tick += (_, _) => { _saveExpanded.Stop(); SaveExpanded(); };

        Tree.ItemsSource = _roots;
        Tree.AddHandler(TreeViewItem.SelectedEvent, new RoutedEventHandler((_, e) => (e.OriginalSource as TreeViewItem)?.BringIntoView()));
        Tree.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (ItemUnder<TreeViewItem>(e.OriginalSource) is { DataContext: SideNode n }) n.IsSelected = true;
        };
        Tree.ContextMenuOpening += (_, e) =>
        {
            var n = ItemUnder<TreeViewItem>(e.OriginalSource)?.DataContext as SideNode;
            Tree.ContextMenu = TreeMenu(n);
        };
        Tree.ContextMenu = new ContextMenu();
        Tree.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragStart = e.GetPosition(null);
            // A double-click would toggle a folder twice (once per click below, once by TreeView): one per click is enough.
            if (e.ClickCount == 2 && ItemUnder<TreeViewItem>(e.OriginalSource) is { DataContext: SideNode { IsNote: false } }) e.Handled = true;
        };
        // One click on a folder's row opens or closes it (not just the arrow).
        Tree.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemUnder<System.Windows.Controls.Primitives.ToggleButton>(e.OriginalSource) is not null) return;
            if (ItemUnder<TreeViewItem>(e.OriginalSource) is not { DataContext: SideNode { IsNote: false } n } || n.Children.Count == 0) return;
            var p = e.GetPosition(null);
            if (Math.Abs(p.X - _dragStart.X) > 4 || Math.Abs(p.Y - _dragStart.Y) > 4) return;
            n.IsExpanded = !n.IsExpanded;
        };
        Tree.PreviewMouseMove += TreeDragStart;
        Tree.DragOver += TreeDragOver;
        Tree.Drop += TreeDrop;
        Tree.KeyDown += TreeKeys;
        // A click on empty space below the rows clears the selection, so a new note goes to the top level.
        Tree.MouseLeftButtonDown += (_, e) =>
        {
            if (ItemUnder<TreeViewItem>(e.OriginalSource) is null && Selected is { } s) s.IsSelected = false;
        };

        NewNoteButton.Click += (_, _) => NewNote();
        FirstNote.Click += (_, _) => NewNote();
        UpdateButton.Click += (_, _) => UpdateClicked?.Invoke();
        NewFolderButton.Click += (_, _) => NewFolder(SelectedFolder());
        CollapseAllButton.Click += (_, _) => ToggleAllFolders();

        Marks.Mark("view: tree events");
        SetupEditor();
        Marks.Mark("view: editor + toolbar");
        FixTabbedSearchText();
        Marks.Mark("view: tab search fix check");
        // Today's size for the growth chart: it measures the whole file, so it waits until the window is up and idle.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => { try { _store.RecordUsage(); } catch { /* history only */ } });
        BuildSearch();
        Marks.Mark("view: search bar");
        _section = settings.Section;
        BuildTree();
        Marks.Mark("view: tree");
        if (settings.LastNote is { } last && _store.Load(last) is { Trashed: false })
            OpenNote(last, []);
        Marks.Mark("view: last note");
        ApplyLayoutMode();
        PreviewKeyDown += OnKeys;
        Marks.Mark("view: layout mode");
    }

    public void SaveLayout()
    {
        RememberSpot();
        SaveNow();
        if (_settings.SidebarOpen && !_settings.Focus && SideCol.ActualWidth > 50) _settings.SideWidth = SideCol.ActualWidth;
        _settings.Collapsed = CollapsedNow();
        _settings.Save();
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (ctrl && e.Key == Key.F && !shift) { FocusSearch(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.N) { NewFolder(SelectedFolder()); e.Handled = true; }
        else if (ctrl && e.Key == Key.N) { NewNote(); e.Handled = true; }
        else if (ctrl && e.Key == Key.S) { SaveNow(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.L) { ToggleLineNumbers(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.B) { ToggleBlur(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.K) { ToggleChecklist(); e.Handled = true; }
        else if (ctrl && shift && e.Key == Key.C) { OpenCalculator(); e.Handled = true; }
        else if (ctrl && !shift && e.Key == Key.T) { AddTab(); e.Handled = true; }
        else if (ctrl && e.Key == Key.PageDown && _tabs.Count > 1) { SwitchTab((_tab + 1) % _tabs.Count); e.Handled = true; }
        else if (ctrl && e.Key == Key.PageUp && _tabs.Count > 1) { SwitchTab((_tab - 1 + _tabs.Count) % _tabs.Count); e.Handled = true; }
        else if (ctrl && e.Key == Key.OemPipe) { ToggleSidebar(); e.Handled = true; }
        else if (e.Key == Key.F11) { ToggleFocus(); e.Handled = true; }
    }

    private Window? Owner => Window.GetWindow(this);

    // ── sidebar / focus mode ──

    public bool FocusMode => _settings.Focus;

    private const double UsualSide = 260, MaxSide = 1000;

    private void SplitEdgeNormal()
    {
        SplitLine.Width = 1;
        SplitLine.Margin = new Thickness(0);
        SplitLine.SetResourceReference(Border.BackgroundProperty, "Line");
    }

    public void ToggleSidebar()
    {
        if (_settings.Focus) { _settings.Focus = false; _settings.SidebarOpen = true; }
        else
        {
            if (_settings.SidebarOpen && SideCol.ActualWidth > 50) _settings.SideWidth = SideCol.ActualWidth;
            _settings.SidebarOpen = !_settings.SidebarOpen;
        }
        ApplyLayoutMode();
        _settings.Save();
    }

    /// <summary>Writing only: no sidebar, toolbar or status line, a slim title bar (F11 again to come back).</summary>
    public void ToggleFocus()
    {
        if (!_settings.Focus && _settings.SidebarOpen && SideCol.ActualWidth > 50) _settings.SideWidth = SideCol.ActualWidth;
        _settings.Focus = !_settings.Focus;
        ApplyLayoutMode();
        _settings.Save();
        if (_openId is not null) Editor.Focus();
    }

    private void ApplyLayoutMode()
    {
        var side = _settings.SidebarOpen && !_settings.Focus;
        Sidebar.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        SplitLine.Visibility = SideSplitter.Visibility = Sidebar.Visibility;
        SideCol.MinWidth = side ? 170 : 0;
        SideCol.Width = side ? new GridLength(Math.Clamp(_settings.SideWidth, 170, MaxSide)) : new GridLength(0);
        var chrome = _settings.Focus ? Visibility.Collapsed : Visibility.Visible;
        ToolbarBar.Visibility = _file is not null ? Visibility.Collapsed : chrome;
        StatusBar.Visibility = chrome;
        NoteMeta.Visibility = chrome;
        if (_openId is not null) BuildTabStrip();
        LayoutModeChanged?.Invoke();
    }

    // ── the tree ──

    // The selected row, kept from the rows' own data: the list only makes rows for what's in view, so its own
    // SelectedItem can't know about a row that's scrolled away (or not made yet).
    private SideNode? _selected;
    private SideNode? Selected => _selected;

    private void NodeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SideNode.IsSelected) || sender is not SideNode n) return;
        if (!n.IsSelected)
        {
            if (_selected == n) _selected = null;
            return;
        }
        if (_selected is { } old && old != n) old.IsSelected = false;   // one row at a time, on screen or not
        _selected = n;
        if (n.IsNote && n.Id != _openId) OpenNote(n.Id, []);
    }
    private string? SelectedFolder() => Selected?.FolderId;

    /// <summary>Rebuilds the tree from the database, keeping what's open, selected and expanded.</summary>
    public void BuildTree()
    {
        _building = true;
        try { BuildTreeCore(); }
        finally { _building = false; }
        UpdateCollapseButton();
    }

    private void BuildTreeCore()
    {
        var expandedNow = _roots.Count == 0 ? null : _roots.SelectMany(r => r.Walk()).Where(n => n.Kind != NodeKind.Note).ToDictionary(n => n.Id, n => n.IsExpanded);
        var selectedId = Selected?.Id;
        _selected = null;
        _roots.Clear();
        _folders.Clear();
        _notes.Clear();

        bool Expanded(string id) => expandedNow?.TryGetValue(id, out var e) == true ? e : !_settings.Collapsed.Contains(id);

        _tagById = _tags.All().ToDictionary(t => t.Id);
        LoadSections();
        var cats = _cats.Values.ToList();
        var byParent = cats.GroupBy(c => c.Parent ?? "").ToDictionary(g => g.Key, g => g.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        void Add(Category c, SideNode? parent, ICollection<SideNode> into, int depth)
        {
            if (depth > 40) return;
            var n = new SideNode(NodeKind.Folder, c.Id, c.Name, parent) { TagIcons = Chips(c.Tags) };
            _folders[c.Id] = n;
            into.Add(n);
            if (byParent.TryGetValue(c.Id, out var kids))
                foreach (var k in kids) Add(k, n, n.Children, depth + 1);
        }
        // Only the section shown. Its top level: straight under the section's own folder; in the first section, folders
        // with no parent or one that's gone (deleted on another PC), other than the sections themselves.
        bool Top(Category c) => _section is not null ? c.Parent == _section : (c.Parent is null || !_known.Contains(c.Parent)) && !NoteStore.IsSection(c, _known);
        foreach (var c in cats.Where(Top).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            Add(c, null, _roots, 0);

        // Notes go after their folder's sub-folders, A to Z (so they don't jump around while you type).
        foreach (var r in _store.Notes(null).Where(r => SectionOf(r.Cat) == _section).OrderBy(r => Title(r.Title), StringComparer.CurrentCultureIgnoreCase))
        {
            var parent = r.Cat is not null && _folders.TryGetValue(r.Cat, out var f) ? f : null;
            var n = new SideNode(NodeKind.Note, r.Id, Title(r.Title), parent) { Updated = r.Updated, Preview = r.Preview, TagIcons = Chips(r.Tags) };
            (parent?.Children ?? (ICollection<SideNode>)_roots).Add(n);
            _notes[r.Id] = n;
        }

        _trash = new SideNode(NodeKind.Trash, SideNode.TrashId, "Trash", null);
        foreach (var r in _store.Notes(null, trash: true).Where(r => SectionOf(r.Cat) == _section))
        {
            var n = new SideNode(NodeKind.Note, r.Id, Title(r.Title), _trash) { Updated = r.Updated, Preview = r.Preview, TagIcons = Chips(r.Tags) };
            _trash.Children.Add(n);
            _notes[r.Id] = n;
        }
        _roots.Add(_trash);

        foreach (var n in _roots.SelectMany(r => r.Walk())) n.PropertyChanged += NodeChanged;
        foreach (var n in _roots.SelectMany(r => r.Walk()).Where(n => n.Kind != NodeKind.Note))
        {
            n.IsExpanded = Expanded(n.Id);
            n.Count = n.Walk().Count(x => x.IsNote);
            n.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SideNode.IsExpanded) || _building) return;
                UpdateCollapseButton();
                _saveExpanded.Stop();
                _saveExpanded.Start();
            };
        }
        UpdateCollapseButton();
        BuildSectionTabs();
        _store.Counts(out var everyNote, out _, out _);
        EmptyTitle.Text = everyNote == 0 ? "Welcome to pxd Notepad" : "No note open";
        EmptyText.Text = everyNote == 0 ? "Everything you write is saved as you type." : "Pick one on the left, or press Ctrl+N for a new one.";
        FirstUse.Visibility = everyNote == 0 ? Visibility.Visible : Visibility.Collapsed;

        var pick = (_openId is not null && _notes.TryGetValue(_openId, out var open) ? open : null)
                   ?? (selectedId is not null ? (_folders.GetValueOrDefault(selectedId) ?? _notes.GetValueOrDefault(selectedId)) : null);
        if (pick is not null) Reveal(pick);
    }

    /// <summary>A note's tags (ids, space-separated) as icons, in the order the tags are listed.</summary>
    private IReadOnlyList<TagChip> Chips(string tags)
    {
        var ids = TagStore.Split(tags);
        if (ids.Length == 0) return [];
        return _tagById.Values.Where(t => ids.Contains(t.Id)).Select(t => new TagChip(t.Id, t.Name, TagIcons.For(t))).ToList();
    }

    public TagStore Tags => _tags;

    /// <summary>The tag manager; afterwards the tree shows any changed icons.</summary>
    public void OpenTags()
    {
        var w = new TagsWindow(_tags, _sections, _section) { Owner = Owner };
        w.ShowDialog();
        if (w.Changed) BuildTree();
        if (w.SearchFor is { Length: > 0 } s) { SearchBox.Text = s; FocusSearch(); }
    }

    /// <summary>The section a tag belongs to (a section that's gone: the first one).</summary>
    public static string? HomeOf(Tag t, IReadOnlyList<Section> sections) => sections.Any(s => s.Id == t.Sec) ? t.Sec : null;

    /// <summary>
    /// Tags for a note or folder: this section's, and any from elsewhere it already has (so they can come off). The
    /// other sections' tags are there to use, one level down.
    /// </summary>
    internal MenuItem TagsMenu(SideNode n)
    {
        var menu = new MenuItem { Header = "Tags" };
        var folder = n.IsFolder;
        var on = folder ? _tags.TagsOfFolder(n.Id) : _tags.TagsOf(n.Id);
        void Add(ItemsControl into, Tag t)
        {
            var i = new MenuItem { Header = t.Name, IsCheckable = true, IsChecked = on.Contains(t.Id), Icon = new Image { Source = TagIcons.For(t), Width = 16, Height = 16 }, StaysOpenOnClick = true };
            i.Click += (_, _) =>
            {
                i.IsChecked = folder ? _tags.ToggleFolder(n.Id, t.Id) : _tags.Toggle(n.Id, t.Id);
                n.TagIcons = Chips(string.Join(' ', folder ? _tags.TagsOfFolder(n.Id) : _tags.TagsOf(n.Id)));
                if (SearchText.Length > 0) RunSearch();
            };
            into.Items.Add(i);
        }
        var tags = _tagById.Values.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var t in tags.Where(t => HomeOf(t, _sections) == _section || on.Contains(t.Id))) Add(menu, t);
        foreach (var s in _sections.Where(s => s.Id != _section))
        {
            var theirs = tags.Where(t => HomeOf(t, _sections) == s.Id && !on.Contains(t.Id)).ToList();   // (those it has are listed above)
            if (theirs.Count == 0) continue;
            var more = new MenuItem { Header = $"From {s.Name}" };
            foreach (var t in theirs) Add(more, t);
            if (menu.Items.Count > 0 && menu.Items[^1] is not MenuItem { HasItems: true }) menu.Items.Add(new Separator());
            menu.Items.Add(more);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = tags.All(t => HomeOf(t, _sections) != _section) ? "Make a tag…" : "New or edit tags…" };
        manage.Click += (_, _) => OpenTags();
        menu.Items.Add(manage);
        return menu;
    }

    private static string Title(string t) => string.IsNullOrWhiteSpace(t) ? "Untitled" : t.Trim();

    /// <summary>Expands a row's folders and selects it.</summary>
    private void Reveal(SideNode n)
    {
        for (var p = n.Parent; p is not null; p = p.Parent) p.IsExpanded = true;
        n.IsSelected = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (n.IsSelected) ScrollToRow(n); });
    }

    /// <summary>The row for a node, scrolled into view: the rows on the way are made first if the list hasn't yet.</summary>
    internal TreeViewItem? ScrollToRow(SideNode n)
    {
        var path = new List<SideNode>();
        for (var p = n; p is not null; p = p.Parent) path.Insert(0, p);
        ItemsControl level = Tree;
        TreeViewItem? row = null;
        foreach (var item in path)
        {
            row = level.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
            if (row is null)
            {
                var index = level.Items.IndexOf(item);
                if (index < 0 || RowsPanel(level) is not { } panel) return null;
                panel.BringIndexIntoViewPublic(index);
                row = level.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
                if (row is null) return null;
            }
            level = row;
        }
        row?.BringIntoView();
        return row;
    }

    private static VirtualizingStackPanel? RowsPanel(ItemsControl level)
    {
        level.ApplyTemplate();
        var presenter = FindChild<ItemsPresenter>(level);
        if (presenter is null) { level.UpdateLayout(); presenter = FindChild<ItemsPresenter>(level); }
        if (presenter is null) return null;
        presenter.ApplyTemplate();
        if (VisualTreeHelper.GetChildrenCount(presenter) == 0) level.UpdateLayout();
        return VisualTreeHelper.GetChildrenCount(presenter) > 0 ? VisualTreeHelper.GetChild(presenter, 0) as VirtualizingStackPanel : null;
    }

    private static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (c is TreeViewItem) continue;   // not into the rows below
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    private void SelectNote(string id)
    {
        if (_notes.TryGetValue(id, out var n) && !n.IsSelected) Reveal(n);
    }

    /// <summary>A note's title changed: rename and re-sort its row without rebuilding.</summary>
    private void UpdateNoteRow(string id, string title, string plain)
    {
        if (!_notes.TryGetValue(id, out var n)) return;
        n.Updated = Db.Now();
        n.Preview = NoteStore.Preview(plain);
        var name = Title(title);
        if (n.Name == name) return;
        n.Name = name;
        var list = n.Parent?.Children ?? _roots;
        var from = list.IndexOf(n);
        var notes = list.Where(x => x.IsNote && x != n).ToList();
        var after = notes.LastOrDefault(x => string.Compare(x.Name, name, StringComparison.CurrentCultureIgnoreCase) <= 0);
        var to = after is null ? list.Count(x => !x.IsNote && x.Kind != NodeKind.Trash) : list.IndexOf(after) + (list.IndexOf(after) < from ? 1 : 0);
        if (n.Parent is null && to >= list.Count) to = list.Count - 1;   // Trash stays last
        to = Math.Clamp(to, 0, list.Count - 1);
        if (to != from) list.Move(from, to);
        n.IsSelected = true;
    }

    private readonly System.Windows.Threading.DispatcherTimer _saveExpanded = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _building;
    private const string CollapseGlyph = "M4,6.5 L8,3 L12,6.5 M4,13 L8,9.5 L12,13";
    private const string ExpandGlyph = "M4,3 L8,6.5 L12,3 M4,9.5 L8,13 L12,9.5";

    /// <summary>Folders that can open or close (have something in them), Trash included.</summary>
    private IEnumerable<SideNode> Openable() =>
        _roots.SelectMany(r => r.Walk()).Where(n => n.Kind != NodeKind.Note && n.Children.Count > 0);

    public bool AllCollapsed => Openable().All(n => !n.IsExpanded);

    /// <summary>"Collapse all" while anything is open; "Expand all" once everything is closed.</summary>
    private void UpdateCollapseButton()
    {
        var expand = AllCollapsed && Openable().Any();
        CollapseAllButton.Content = MarkupWindow.Glyph(expand ? ExpandGlyph : CollapseGlyph);
        CollapseAllButton.ToolTip = expand ? "Expand all folders" : "Collapse all folders";
    }

    /// <summary>Closes every folder, or (when they're all closed) opens every folder (Trash stays closed).</summary>
    public void ToggleAllFolders()
    {
        var expand = AllCollapsed;
        _building = true;
        try
        {
            foreach (var n in Openable())
                n.IsExpanded = expand && n.Kind != NodeKind.Trash;
        }
        finally
        {
            _building = false;
        }
        UpdateCollapseButton();
        SaveExpanded();
    }

    /// <summary>Which folders are closed, saved right away (not just when the app closes).</summary>
    public void SaveExpanded()
    {
        _settings.Collapsed = CollapsedNow();
        _settings.Save();
    }

    private void RefreshCounts()
    {
        foreach (var n in _roots.SelectMany(r => r.Walk()).Where(n => n.Kind != NodeKind.Note))
            n.Count = n.Walk().Count(x => x.IsNote);
    }

    private void TreeKeys(object sender, KeyEventArgs e)
    {
        if (Selected is not { } n) return;
        if (e.Key == Key.F2)
        {
            if (n.IsFolder) Rename(n);
            else if (n.IsNote && !n.InTrash) { TitleBox.Focus(); TitleBox.SelectAll(); }
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            if (n.IsFolder) DeleteFolder(n);
            else if (n.IsNote) TrashOrPurge(n);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && n.IsNote)
        {
            Editor.Focus();
            e.Handled = true;
        }
    }

    private ContextMenu TreeMenu(SideNode? n)
    {
        var m = new ContextMenu();
        MenuItem Item(ItemsControl into, string text, Action a, string? keys = null)
        {
            var i = new MenuItem { Header = text, InputGestureText = keys ?? "" };
            i.Click += (_, _) => a();
            into.Items.Add(i);
            return i;
        }
        if (n is null)
        {
            Item(m, "New note", () => NewNote(null), "Ctrl+N");
            Item(m, "New folder", () => NewFolder(null), "Ctrl+Shift+N");
            Item(m, "Tags…", OpenTags);
            return m;
        }
        if (n.Kind == NodeKind.Trash)
        {
            Item(m, "Empty trash…", EmptyTrash);
            return m;
        }
        if (n.IsNote && n.InTrash)
        {
            Item(m, "Restore", () => { _store.Trash(n.Id, false); BuildTree(); });
            Item(m, "Delete for good…", () => TrashOrPurge(n), "Del");
            return m;
        }
        if (n.IsFolder)
        {
            Item(m, "New note here", () => NewNote(n.Id), "Ctrl+N");
            Item(m, "New sub-folder", () => NewFolder(n.Id), "Ctrl+Shift+N");
            m.Items.Add(new Separator());
            Item(m, "Rename…", () => Rename(n), "F2");
            m.Items.Add(TagsMenu(n));
            m.Items.Add(MoveMenu(n));
            Item(m, "Make this a section", () => FolderToSection(n.Id));
            Item(m, "Delete folder…", () => DeleteFolder(n), "Del");
            return m;
        }
        Item(m, "Rename", () => { if (n.Id != _openId) OpenNote(n.Id, []); TitleBox.Focus(); TitleBox.SelectAll(); }, "F2");
        m.Items.Add(TagsMenu(n));
        var dated = new MenuItem { Header = "Date each day's entries", IsCheckable = true, IsChecked = n.Id == _openId ? _daily : DocSerializer.ReadDaily(_store.Load(n.Id)?.Doc ?? "") };
        dated.Click += (_, _) => { if (n.Id != _openId) OpenNote(n.Id, []); ToggleDaily(); };
        m.Items.Add(dated);
        m.Items.Add(MoveMenu(n));
        Item(m, "Duplicate", () =>
        {
            SaveNow();
            if (_store.Load(n.Id) is not { } f) return;
            var id = _store.NewNote(f.Cat, Title(f.Title) + " (copy)", f.Doc, f.Body);
            if (_tags.TagsOf(n.Id) is { Length: > 0 } copyTags) _tags.SetTags(id, copyTags);
            BuildTree();
            OpenNote(id, []);
        });
        m.Items.Add(new Separator());
        Item(m, "Move to Trash", () => TrashOrPurge(n), "Del");
        return m;
    }

    /// <summary>"Move to ▸" with every folder (and the top level).</summary>
    private MenuItem MoveMenu(SideNode n)
    {
        var move = new MenuItem { Header = "Move to" };
        void Add(string label, string? target)
        {
            var i = new MenuItem { Header = label };
            i.Click += (_, _) => MoveTo(n, target);
            move.Items.Add(i);
        }
        Add("Top level", null);
        foreach (var f in _roots.Where(r => r.IsFolder).SelectMany(r => r.Walk()).Where(x => x.IsFolder))
        {
            if (n.IsFolder && f.Walk().Contains(n)) continue;   // not into itself
            Add(new string(' ', f.Depth * 3) + f.Name, f.Id);
        }
        if (_sections.Count > 1) move.Items.Add(new Separator());
        foreach (var s in _sections.Where(s => s.Id != _section))
        {
            var i = new MenuItem { Header = "Section: " + s.Name };
            i.Click += (_, _) => MoveToSection(n, s.Id);
            move.Items.Add(i);
        }
        return move;
    }

    private void MoveTo(SideNode n, string? folder) => MoveTo(n, folder, _section);

    /// <summary>Moves a note or folder into a folder, or (no folder) to the top level of a section.</summary>
    private void MoveTo(SideNode n, string? folder, string? section)
    {
        SaveNow();
        var target = folder ?? section;
        if (n.IsNote)
        {
            if (_store.Load(n.Id)?.Trashed == true) _store.Trash(n.Id, false);
            _store.MoveNote(n.Id, target);
        }
        else if (n.IsFolder && !_store.MoveCategory(n.Id, target)) return;
        if (folder is not null && _folders.TryGetValue(folder, out var f)) f.IsExpanded = true;
        BuildTree();
        if (n.IsNote && n.Id == _openId) UpdateMeta();
    }

    private void NewFolder(string? parent)
    {
        var where = parent is not null && _folders.TryGetValue(parent, out var p) ? $" inside {p.Name}" : "";
        var name = Dialogs.Prompt(Owner, parent is null ? "New folder" : "New sub-folder", $"Name the new folder{where}:", "", "Create");
        if (name is null) return;
        var c = _store.AddCategory(name, parent ?? _section);
        if (parent is not null && _folders.TryGetValue(parent, out var pn)) pn.IsExpanded = true;
        BuildTree();
        if (_folders.TryGetValue(c.Id, out var node)) Reveal(node);
    }

    private void Rename(SideNode n)
    {
        var name = Dialogs.Prompt(Owner, "Rename folder", "New name:", n.Name, "Rename");
        if (name is null || name == n.Name) return;
        _store.RenameCategory(n.Id, name);
        BuildTree();
        UpdateMeta();
    }

    private void DeleteFolder(SideNode n)
    {
        var up = n.Parent is { IsFolder: true } ? n.Parent.Name : "the top level";
        if (!Dialogs.Confirm(Owner, "Delete folder", $"Delete the folder \"{n.Name}\"? Its notes and sub-folders aren't deleted: they move up to {up}.", "Delete folder", danger: true))
            return;
        _store.DeleteCategory(n.Id);
        BuildTree();
        UpdateMeta();
    }

    private void EmptyTrash()
    {
        var count = _trash?.Count ?? 0;
        if (count == 0) return;
        if (!Dialogs.Confirm(Owner, "Empty trash", $"Delete the {count} note{(count == 1 ? "" : "s")} in Trash for good? This can't be undone (on any PC that syncs).", "Delete for good", danger: true))
            return;
        _store.EmptyTrash([.. _trash!.Children.Select(n => n.Id)]);   // this section's Trash only
        if (_openId is not null && _store.Load(_openId) is null) CloseNote();
        BuildTree();
    }

    public static string When(long ms)
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
        var now = DateTime.Now;
        if (t.Date == now.Date) return t.ToString("h:mm tt");
        if (t.Date == now.Date.AddDays(-1)) return "Yesterday";
        if ((now - t).TotalDays < 7) return t.ToString("dddd");
        return t.Year == now.Year ? t.ToString("MMM d") : t.ToString("MMM d, yyyy");
    }

    private void TrashOrPurge(SideNode n)
    {
        var note = _store.Load(n.Id);
        if (note is null) return;
        if (note.Trashed)
        {
            if (!Dialogs.Confirm(Owner, "Delete note", $"Delete \"{n.Name}\" for good? This can't be undone.", "Delete for good", danger: true)) return;
            _store.Purge(n.Id);
        }
        else
        {
            if (n.Id == _openId) SaveNow();
            _store.Trash(n.Id, true);
        }
        if (n.Id == _openId) CloseNote();
        BuildTree();
    }

    public void NewNote() => NewNote(SelectedFolder());

    private void NewNote(string? folder)
    {
        SaveNow();
        if (Selected?.InTrash == true) folder = null;
        var id = _store.NewNote(folder ?? _section, "", _settings.DailyByDefault ? """{"v":1,"daily":1,"b":[]}""" : "");
        if (folder is not null && _folders.TryGetValue(folder, out var f)) f.IsExpanded = true;
        BuildTree();
        OpenNote(id, []);
        TitleBox.Focus();
    }

    // ── dragging notes and folders around the tree ──

    private static T? ItemUnder<T>(object source) where T : DependencyObject
    {
        var d = source as DependencyObject;
        while (d is not null and not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private void TreeDragStart(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(null);
        if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (ItemUnder<TreeViewItem>(e.OriginalSource) is not { DataContext: SideNode n } || n.Kind == NodeKind.Trash) return;
        if (ItemUnder<System.Windows.Controls.Primitives.ToggleButton>(e.OriginalSource) is not null) return;
        SaveNow();
        DragDrop.DoDragDrop(Tree, new DataObject("pxdNotepad.Node", n.Id), DragDropEffects.Move);
    }

    private SideNode? Dragged(DragEventArgs e) =>
        e.Data.GetData("pxdNotepad.Node") is string id ? _folders.GetValueOrDefault(id) ?? _notes.GetValueOrDefault(id) : null;

    /// <summary>Where a drop lands: a folder (or the folder of the note it's on), Trash, or the top level (empty space).</summary>
    private (bool Ok, bool Trash, string? Folder) Target(DragEventArgs e, SideNode dragged)
    {
        var under = ItemUnder<TreeViewItem>(e.OriginalSource)?.DataContext as SideNode;
        if (under?.Kind == NodeKind.Trash || under?.InTrash == true) return (dragged.IsNote, true, null);
        var folder = under?.FolderId;
        if (dragged.IsFolder && folder is not null && _folders.TryGetValue(folder, out var f) && f.Walk().Contains(dragged) && f != dragged.Parent)
            return (false, false, null);   // into itself
        if (dragged.IsFolder && folder == dragged.Id) return (false, false, null);
        return (true, false, folder);
    }

    private void TreeDragOver(object sender, DragEventArgs e)
    {
        var d = Dragged(e);
        e.Effects = d is not null && Target(e, d).Ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void TreeDrop(object sender, DragEventArgs e)
    {
        if (Dragged(e) is not { } d) return;
        var (ok, trash, folder) = Target(e, d);
        if (!ok) return;
        if (trash)
        {
            if (d.Id == _openId) CloseNote();
            _store.Trash(d.Id, true);
            BuildTree();
            return;
        }
        MoveTo(d, folder);
    }

    // ── sync ──

    /// <summary>Another PC's changes arrived (called on the UI thread).</summary>
    public void OnRemoteChanges(SyncChanges ch)
    {
        foreach (var id in ch.Images) _images.Forget(id);
        if (ch.Tags) TagIcons.Forget();
        if (ch.Categories) LoadSections();   // before the open note is looked up in them
        if (_openId is not null && ch.Notes.Contains(_openId) && !_dirty)
        {
            var full = _store.Load(_openId);
            if (full is null || full.Trashed) CloseNote();
            else if (full.Ver != _openVer) OpenNote(_openId, [], keepScroll: true);
        }
        if (ch.Categories || ch.Tags || ch.Notes.Count > 0) BuildTree();
        if (SearchText.Length > 0) RunSearch();
    }

    /// <summary>A newer version than this one, if one's been found.</summary>
    internal pxdStandard.UpdateCheck.Result? Update { get; private set; }
    public event Action? UpdateClicked;

    /// <summary>The quiet line at the bottom that says there's a newer version (null: none).</summary>
    internal void ShowUpdate(pxdStandard.UpdateCheck.Result? r)
    {
        Update = r;
        UpdateButton.Visibility = r is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateButton.Content = r is null ? "" : $"Version {AppInfo.Text(r.Latest!)} is available";
        UpdateButton.ToolTip = "See it in Settings → About & updates";
    }

    public NoteStore Store => _store;
    public ImageStore ImagesStore => _images;
}

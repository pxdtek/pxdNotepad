using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using pxdNotepad.Data;
using pxdNotepad.Sync;
using pxdStandard;

namespace pxdNotepad.Views;

public sealed class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Path _syncIcon;
    private readonly Button _syncButton;
    private readonly Path _focusGlyph;
    private readonly List<Button> _barButtons = [];
    private readonly Button _side, _focus, _theme, _gear, _pin, _calc;
    private readonly Path _pinGlyph;
    private Chrome.Bar _bar = null!;
    private Chrome.PlacementTracker? _placement;
    private bool? _shownFocus;
    public const string NormalSpot = "main", WritingSpot = "main-focus";
    private const string FocusOn = "M2,6 L2,2 L6,2 M10,2 L14,2 L14,6 M14,10 L14,14 L10,14 M6,14 L2,14 L2,10";
    private const string FocusOff = "M6,2 L6,6 L2,6 M14,6 L10,6 L10,2 M10,14 L10,10 L14,10 M2,10 L6,10 L6,14";
    public MainView View { get; }
    public SyncService Sync { get; }

    private const string CloudGlyph = "M5,13.5 L12.5,13.5 C14.4,13.5 15.5,12.2 15.5,10.6 C15.5,9 14.3,7.8 12.8,7.7 C12.4,5.4 10.6,4 8.5,4 C6.3,4 4.6,5.5 4.2,7.6 C2.6,7.9 1.5,9.1 1.5,10.6 C1.5,12.2 2.9,13.5 5,13.5 Z";

    public MainWindow(NoteStore store, AppSettings settings)
    {
        _settings = settings;
        Width = 1320;
        Height = 820;
        MinWidth = 300;
        MinHeight = 150;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        View = new MainView(store, settings);

        _syncIcon = new Path { Data = Geometry.Parse(CloudGlyph), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None, StrokeLineJoin = PenLineJoin.Round };
        _syncIcon.SetResourceReference(Shape.StrokeProperty, "Faint");
        _syncButton = TitleButton(_syncIcon, "Sync is off: click to set it up", () =>
        {
            if (_settings.GetSyncKey() is null) OpenSettings(sync: true);
            else _ = Sync!.SyncNowAsync();
        });
        var themeGlyph = new Path { Data = Geometry.Parse("M12.5,10.2 C11.9,10.4 11.3,10.5 10.7,10.5 C7.8,10.5 5.5,8.2 5.5,5.3 C5.5,4.7 5.6,4.1 5.8,3.5 C3.6,4.3 2,6.4 2,8.9 C2,12 4.5,14.5 7.6,14.5 C10.1,14.5 12.2,12.9 12.5,10.2 Z"), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None };
        themeGlyph.SetResourceReference(Shape.StrokeProperty, "TitleText");
        var theme = _theme = TitleButton(themeGlyph, "Dark / light", ToggleTheme);
        var gearGlyph = new Path { Data = Geometry.Parse("M8.5,6 A2.5,2.5 0 1 1 8.49,6 Z M8.5,1.5 L8.5,3.2 M8.5,13.8 L8.5,15.5 M1.5,8.5 L3.2,8.5 M13.8,8.5 L15.5,8.5 M3.5,3.5 L4.8,4.8 M12.2,12.2 L13.5,13.5 M3.5,13.5 L4.8,12.2 M12.2,4.8 L13.5,3.5"), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        gearGlyph.SetResourceReference(Shape.StrokeProperty, "TitleText");
        var gear = _gear = TitleButton(gearGlyph, "Settings", () => OpenSettings());
        var sideGlyph = new Path { Data = Geometry.Parse("M2,3 L14,3 L14,13 L2,13 Z M6,3 L6,13"), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None };
        sideGlyph.SetResourceReference(Shape.StrokeProperty, "TitleText");
        var side = _side = TitleButton(sideGlyph, "Show / hide the notes list (Ctrl+\\)", View.ToggleSidebar);
        _focusGlyph = new Path { Data = Geometry.Parse(FocusOn), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _focusGlyph.SetResourceReference(Shape.StrokeProperty, "TitleText");
        var focus = _focus = TitleButton(_focusGlyph, "Writing mode: just the page (F11)", View.ToggleFocus);
        _pinGlyph = new Path { Data = Geometry.Parse("M9.6,1.6 L14.4,6.4 L12.6,7 L9.9,9.7 L10.1,12.9 L8.9,14.1 L1.9,7.1 L3.1,5.9 L6.3,6.1 L9,3.4 Z M5.4,10.6 L1.6,14.4"), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        _pin = TitleButton(_pinGlyph, "Keep on top", TogglePin);
        var calcGlyph = new Path { Data = Geometry.Parse("M3.5,1.5 L12.5,1.5 L12.5,14.5 L3.5,14.5 Z M5.6,3.8 L10.4,3.8 L10.4,6.1 L5.6,6.1 Z M5.7,8.7 L5.8,8.7 M8,8.7 L8.1,8.7 M10.3,8.7 L10.4,8.7 M5.7,11.7 L5.8,11.7 M8,11.7 L8.1,11.7 M10.3,11.7 L10.4,11.7"), Width = 17, Height = 17, StrokeThickness = 1.4, Stretch = Stretch.None, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        calcGlyph.SetResourceReference(Shape.StrokeProperty, "TitleText");
        _calc = TitleButton(calcGlyph, "Calculator (Ctrl+Shift+C)", () => OpenCalculator());
        View.CalculatorRequested += () => OpenCalculator();
        var extras = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0) };
        extras.Children.Add(_syncButton);
        extras.Children.Add(side);
        extras.Children.Add(_pin);
        extras.Children.Add(_calc);
        extras.Children.Add(focus);
        extras.Children.Add(theme);
        extras.Children.Add(gear);
        _barButtons.AddRange([_syncButton, side, _pin, _calc, focus, theme, gear]);

        _bar = Chrome.Apply(this, "pxd Notepad", View, BrandIcon.Image, resizable: true, extras: extras, center: View.SearchBar);
        _bar.AddLine("FrameAccent", 2);   // the section's color, all the way round
        View.LayoutModeChanged += ApplyMode;
        ApplyMode();
        SizeChanged += (_, _) => FitTitleBar();
        // Each mode has its own remembered spot: the window opens in the one it was closed in.
        _placement = Chrome.RememberPlacement(this, settings.Focus ? WritingSpot : NormalSpot);

        Sync = new SyncService(AppPaths.Database, () => (_settings.SyncServer, _settings.GetSyncKey()));
        View.Sync = Sync;
        Sync.StatusChanged += s => Dispatcher.BeginInvoke(() => ShowSync(s));
        Sync.RemoteChanged += c => Dispatcher.BeginInvoke(() => View.OnRemoteChanges(c));
        ShowSync(Sync.Status);
        View.UpdateClicked += () => OpenSettings(page: "about");
        _updates.Tick += async (_, _) => await LookForUpdate();
        if (AppInfo.UpdatesItself) _updates.Start();   // (the first look is at start, before this window)
        Closed += (_, _) => _updates.Stop();
        Loaded += (_, _) => { if (_settings.GetSyncKey() is not null) Sync.Kick(TimeSpan.FromSeconds(1)); };
        Activated += (_, _) =>
        {
            if (_settings.GetSyncKey() is not null && (Sync.Status.LastOk is null || DateTime.Now - Sync.Status.LastOk > TimeSpan.FromSeconds(30)))
                Sync.Kick(TimeSpan.FromMilliseconds(400));
        };
        Closing += (_, _) =>
        {
            View.SaveLayout();
            if (_settings.GetSyncKey() is not null)
            {
                // Last changes out before closing (a few seconds at most; the rest goes next time).
                try { Task.Run(() => Sync.SyncNowAsync()).Wait(TimeSpan.FromSeconds(4)); } catch { /* next start */ }
            }
            Sync.Dispose();
        };
    }

    /// <summary>Writing mode: a slim title bar and a window that can go as small as a sticky note; normal: the full 38 px bar.</summary>
    private void ApplyMode()
    {
        var focus = View.FocusMode;
        var h = focus ? 30 : 38;
        _bar.SetHeight(h);
        _bar.SetButtonWidth(focus ? 30 : 34);
        foreach (var b in _barButtons) { b.Height = h; b.Width = focus ? 30 : 34; }
        View.SearchBar.Height = focus ? 22 : 28;
        _focusGlyph.Data = Geometry.Parse(focus ? FocusOff : FocusOn);
        // Smallest window: writing mode is just the page; normal mode keeps room for the notes list and the page.
        void Mins()
        {
            MinWidth = focus ? 300 : 560;
            MinHeight = focus ? 150 : 360;
        }
        if (_placement is null || _shownFocus is null || _shownFocus == focus)
            Mins();
        // Going small: lower the minimum first, then move. Going big: move first, then raise it. One jump either way.
        else if (focus)
            _placement.SwitchTo(WritingSpot, beforeMove: Mins);
        else
            _placement.SwitchTo(NormalSpot, afterMove: Mins);
        _shownFocus = focus;
        ApplyPin();
        FitTitleBar();
    }

    /// <summary>
    /// Fits the title bar to the window's width: the search box shrinks first, then the app's name and the less-used
    /// buttons step aside (theme, settings, notes list, sync). Search, writing mode and the window buttons always stay.
    /// </summary>
    internal void FitTitleBar()
    {
        var focus = View.FocusMode;
        var width = ActualWidth > 0 ? ActualWidth : Width;
        if (double.IsNaN(width) || width <= 0) return;
        var btn = focus ? 30.0 : 34.0;
        var caption = (focus ? 30.0 : 34.0) * 3;
        double search = focus ? 300 : 420, roomy = focus ? 220 : 280, smallest = 96;
        var titleOn = !focus;
        var optional = new List<Button> { _calc, _theme, _gear, _side, _syncButton };   // first to go first
        var shown = new HashSet<Button>(optional);
        double Need() => 12 + 18 + (titleOn ? 9 + 96 : 0) + 16 + search + 16 + (shown.Count + 1 + (focus ? 1 : 0)) * btn + 6 + caption + 4;

        var avail = width - 2;
        if (Need() > avail) search = Math.Max(roomy, search - (Need() - avail));
        if (Need() > avail) titleOn = false;
        foreach (var b in optional)
        {
            if (Need() <= avail) break;
            shown.Remove(b);
        }
        if (Need() > avail) search = Math.Max(smallest, search - (Need() - avail));

        View.SearchBar.Width = search;
        _bar.Title.Visibility = titleOn ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in optional) b.Visibility = shown.Contains(b) ? Visibility.Visible : Visibility.Collapsed;
        // Re-measure the bar now, so the freed space goes to the search box straight away.
        (_focus.Parent as UIElement)?.InvalidateMeasure();
        ((_focus.Parent as FrameworkElement)?.Parent as UIElement)?.InvalidateMeasure();
        View.SearchBar.InvalidateMeasure();
        View.CenterSearchPopup();
    }

    /// <summary>The pin: writing mode floats over other windows, like a sticky note (normal mode never does).</summary>
    public void TogglePin()
    {
        _settings.PinOnTop = !_settings.PinOnTop;
        _settings.Save();
        ApplyPin();
    }

    private void ApplyPin()
    {
        var focus = View.FocusMode;
        Topmost = focus && _settings.PinOnTop;
        _pin.Visibility = focus ? Visibility.Visible : Visibility.Collapsed;
        _pinGlyph.SetResourceReference(Shape.StrokeProperty, _settings.PinOnTop ? "Accent" : "TitleText");
        _pinGlyph.Fill = null;
        _pin.ToolTip = _settings.PinOnTop ? "Kept on top of other windows: click to let it go behind them" : "Keep on top of other windows (writing mode)";
    }

    private static Button TitleButton(UIElement content, string tip, Action click)
    {
        var b = new Button { Content = content, ToolTip = tip };
        b.SetResourceReference(StyleProperty, "TitleBarButton");
        b.Click += (_, _) => click();
        return b;
    }

    private void ShowSync(SyncStatus s)
    {
        var (brush, tip) = s.State switch
        {
            SyncState.Off => ("Faint", "Sync is off: click to set it up"),
            SyncState.Syncing => ("Brand", "Syncing…"),   // (not the section's color: a red one would look like trouble)
            SyncState.Ok => ("Brand", $"Synced {s.LastOk:h:mm tt} · click to sync now"),
            SyncState.Offline => ("Warn", s.Message + (s.LastOk is { } t ? $" · last synced {t:h:mm tt}" : "") + " · click to try again"),
            _ => ("Danger", s.Message + " · click to try again"),
        };
        _syncIcon.SetResourceReference(Shape.StrokeProperty, brush);
        _syncIcon.Opacity = s.State == SyncState.Syncing ? 0.6 : 1;
        _syncButton.ToolTip = tip;
    }

    private void ToggleTheme()
    {
        _settings.Theme = _settings.Theme == "light" ? "dark" : "light";
        App.SetTheme(_settings.Theme);
        _settings.Save();
        View.BuildTree();
    }

    public void OpenSettings(bool sync = false, string? page = null)
    {
        var w = new SettingsWindow(_settings, Sync, View) { Owner = this };
        if (sync || page is not null) w.ShowPage(page ?? "sync");
        w.ShowDialog();
    }

    private readonly System.Windows.Threading.DispatcherTimer _updates = new(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromHours(4) };

    /// <summary>Every few hours while it's open: a newer version gets a quiet line at the bottom, nothing more.</summary>
    internal async Task LookForUpdate()
    {
        if (!_settings.UpdateNotice) return;
        var r = await UpdateCheck.AskAsync(AppInfo.Repo, AppInfo.Asset, AppInfo.Version);
        if (r.Answer == UpdateCheck.Answer.Newer && _settings.UpdateNotice) View.ShowUpdate(r);
    }

    public void BringUp() => Chrome.BringToFront(this);

    private System.Windows.Controls.Primitives.Popup? _calcPopup;

    /// <summary>The calculator, under its button (or under search when the window is too narrow for the button).</summary>
    public Calculator OpenCalculator()
    {
        if (_calcPopup is { IsOpen: true, Child: Calculator open }) { open.FocusSum(); return open; }
        UIElement at = _calc.IsVisible ? _calc : View.SearchBar;
        _calcPopup = Calculator.Open(at, View.SelectedSum(), View.InsertAnswer);
        return (Calculator)_calcPopup.Child;
    }
}

using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using pxdNotepad.Data;
using pxdNotepad.Editor;
using pxdNotepad.Images;
using pxdNotepad.Views;

namespace pxdNotepad;

/// <summary>
/// pxdNotepad.exe --bench --shots DIR (built with -p:PxdBench=true): the Store's and README's screenshots, drawn off
/// screen at twice the size from made-up notes in a temp folder.
/// </summary>
public static class StoreShots
{
    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Send, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        t.Start();
        Dispatcher.PushFrame(frame);
        t.Stop();
    }

    private static HwndSource Host(FrameworkElement root, int w, int h)
    {
        var src = new HwndSource(new HwndSourceParameters("pxdNotepad shots", w, h) { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080, PositionX = -32000, PositionY = -32000 }) { RootVisual = root, SizeToContent = SizeToContent.Manual };
        root.Width = w;
        root.Height = h;
        Pump(200);
        return src;
    }

    private static void Save(FrameworkElement el, string path)
    {
        el.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)(el.ActualWidth * 2), (int)(el.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bmp.Render(el);
        File.WriteAllBytes(path, Png.Encode(bmp));
    }

    private static Border Skin(UIElement child)
    {
        var b = new Border { Child = child };
        b.SetResourceReference(Border.BackgroundProperty, "WindowBg");
        b.SetResourceReference(TextElement.ForegroundProperty, "Text");
        return b;
    }

    /// <summary>A made-up settings screen, to draw on.</summary>
    private static BitmapSource Picture()
    {
        const int w = 1000, h = 520;
        var dv = new DrawingVisual();
        Brush B(string hex) => DocSerializer.Brush(hex)!;
        using (var dc = dv.RenderOpen())
        {
            void Text(string s, double size, string color, double x, double y, bool bold = false) =>
                dc.DrawText(new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, B(color), 1), new Point(x, y));
            dc.DrawRectangle(B("#F4F6FA"), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(B("#1F3A5F"), null, new Rect(0, 0, w, 64));
            Text("Router settings", 26, "#FFFFFF", 28, 13, true);
            dc.DrawRectangle(B("#E3E9F2"), null, new Rect(0, 64, 220, h - 64));
            var y = 92.0;
            foreach (var s in new[] { "Overview", "Wi-Fi", "Devices", "Firewall", "Updates" }) { Text(s, 18, s == "Wi-Fi" ? "#1F6FEB" : "#445066", 32, y, s == "Wi-Fi"); y += 44; }
            Text("Wi-Fi network", 24, "#1B2330", 260, 92, true);
            foreach (var (k, (label, value)) in new[] { ("Name", "Home-5G"), ("Password", "correct-horse-battery"), ("Channel", "Auto (36)"), ("Guest network", "Off") }.Select((x, i) => (i, x)))
            {
                var top = 148 + k * 66;
                Text(label, 17, "#5A6675", 262, top + 10);
                dc.DrawRoundedRectangle(Brushes.White, new Pen(B("#C6D0DE"), 1.5), new Rect(430, top, 380, 46), 6, 6);
                Text(value, 18, "#1B2330", 448, top + 9);
            }
            dc.DrawRoundedRectangle(B("#1F6FEB"), null, new Rect(430, 424, 150, 50), 8, 8);
            Text("Save", 19, "#FFFFFF", 482, 434, true);
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static object T(string text, object? more = null)
    {
        var d = new Dictionary<string, object> { ["t"] = text };
        if (more is not null) foreach (var p in more.GetType().GetProperties()) d[p.Name] = p.GetValue(more)!;
        return d;
    }
    private static object P(params object[] runs) => new { p = runs };
    private static object L(params string[] items) => new { l = "disc", i = items.Select(x => new[] { P(T(x)) }).ToArray() };

    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        var data = Path.Combine(Path.GetTempPath(), "pxdNotepad-shots-" + Guid.NewGuid().ToString("N")[..8]);
        AppPaths.DataDir = data;
        pxdStandard.Chrome.DataDir = data;
        Db.Reset();
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        using var store = new NoteStore();
        var images = new ImageStore(store.Connection);
        ImageBox.Store = images;
        var tags = new TagStore(store.Connection);
        var star = tags.Add("Important", "star", "#FFCC00", null);
        var phone = tags.Add("Call back", "phone", "#34C759", null);
        var key = tags.Add("Access", "key", "#39C5CF", null);

        string Note(string? cat, string title, params object[] blocks)
        {
            var json = JsonSerializer.Serialize(new { v = 1, b = blocks });
            var d = new FlowDocument();
            DocSerializer.Read(d, json);
            DocSerializer.Write(d, null, out var plain);
            return store.NewNote(cat, title, json, plain);
        }

        store.RenameSection(null, "Work");
        var personal = store.AddSection("Personal");
        var clients = store.AddCategory("Clients", null);
        var harbor = store.AddCategory("Harbor Dental", clients.Id);
        var summit = store.AddCategory("Summit Travel", clients.Id);
        var projects = store.AddCategory("Projects", null);
        var howto = store.AddCategory("How-to", null);
        store.SetSection(personal, true);

        var pic = images.Import(Picture());
        var marks = new List<Mark>
        {
            new() { Kind = "blur", X1 = 432, Y1 = 216, X2 = 808, Y2 = 258 },
            new() { Kind = "box", X1 = 426, Y1 = 278, X2 = 816, Y2 = 330, Color = "#FF3B30", Width = 5 },
            new() { Kind = "arrow", X1 = 900, Y1 = 430, X2 = 826, Y2 = 318, Color = "#FF3B30", Width = 8 },
        };
        var flat = MarkDrawing.Flatten(images.Bitmap(pic)!, marks);
        images.SaveEdit(pic, Mark.ToJson(marks), ImageStore.Encode(flat, "image/png"), flat.PixelWidth, flat.PixelHeight);

        var site = Note(harbor.Id, "Site notes",
            P(T("Harbor Dental", new { z = 26, w = 700 })),
            P(T("Front desk "), T("(555) 013-4400"), T("  ·  guide: https://www.example.com/support/front-desk/printers")),
            P(T("Router login "), T("correct-horse-battery", new { x = 1 }), T("   backup runs nightly at "), T("11 pm", new { w = 700, c = "#39C5CF" })),
            new { d = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd") },
            P(T("Moved the Wi-Fi to channel 36. The old one clashed with the office next door.")),
            P(new { img = pic, w = 560 }),
            new { d = DateTime.Today.ToString("yyyy-MM-dd") },
            P(T("Still to do", new { w = 700 })),
            L("Label the new switch ports", "Order two access points", "Call Dana about the scanner"));
        Note(harbor.Id, "Printer setup", P(T("The front desk printer needs the driver from the vendor's site, not the one Windows picks.")));
        Note(summit.Id, "Site notes", P(T("Booking PCs reboot on Sundays. Printer queue clears itself after the reboot.")));
        Note(summit.Id, "Backup schedule", P(T("Nightly to the NAS, weekly to the cloud. Check the printer server's job on Mondays.")));
        Note(projects.Id, "Office move", P(T("Movers on the 14th. Printer and phones go first, then the desks.")));
        Note(projects.Id, "New laptops", P(T("Twelve ordered. Image, join, label.")));
        Note(howto.Id, "Reset a printer queue", P(T("Stop the spooler, empty the folder, start it again. Works for any network printer.")));
        Note(howto.Id, "Phone greetings", P(T("Record a new one before each holiday.")));
        foreach (var n in store.Notes(null))
        {
            if (n.Title == "Site notes" && n.Cat == harbor.Id) tags.SetTags(n.Id, [star.Id, key.Id]);
            if (n.Title == "Office move") tags.SetTags(n.Id, [star.Id]);
            if (n.Title == "Phone greetings") tags.SetTags(n.Id, [phone.Id]);
        }
        var home = store.AddCategory("Home", personal);
        var trips = store.AddCategory("Trips", personal);
        var recipes = store.AddCategory("Recipes", personal);
        var lisbon = Note(trips.Id, "Lisbon in May",
            P(T("Lisbon in May", new { z = 26, w = 700 })),
            P(T("Four days. Hotel near the river, trains from the airport every ten minutes.")),
            P(T("To book", new { w = 700, c = "#C9822A" })),
            L("Flights: compare at https://www.example.com/flights", "Tram 28, early morning", "Dinner on the last night"),
            P(T("Places", new { w = 700, c = "#C9822A" })),
            P(T("The tile museum is closed on Mondays. The market by the station is best before noon. https://www.example.org")));
        Note(home.Id, "Boiler", P(T("Serviced in October. Next one in a year.")));
        Note(home.Id, "Paint colors", P(T("Hall: warm white. Kitchen: sage.")));
        Note(recipes.Id, "Sunday bread", P(T("500 g flour, 350 g water, 10 g salt, 5 g yeast. Overnight in the fridge.")));
        Note(personal, "Gift ideas", P(T("The blue teapot.")));

        const int w = 1180, h = 760;
        MainWindow Window(string theme, Action<AppSettings>? set = null)
        {
            App.SetTheme(theme);
            var s = new AppSettings { Theme = theme, LineNumbers = true, SideWidth = 292, SpellCheck = false, LastNote = site };
            set?.Invoke(s);
            return new MainWindow(store, s);
        }
        void Draw(MainWindow win, string file, int ww = w, int hh = h, Action? before = null)
        {
            win.Width = ww;
            var frame = (FrameworkElement)win.Content;
            win.Content = null;
            var skin = Skin(frame);
            using (Host(skin, ww, hh))
            {
                Pump(400);
                win.FitTitleBar();
                before?.Invoke();
                win.View.Gutter.Reset();
                Pump(400);
                Save(skin, Path.Combine(dir, file));
            }
            skin.Child = null;
            win.Sync.Dispose();
        }

        Draw(Window("dark"), "main.png");
        Draw(Window("light"), "light.png");
        {
            var win = Window("dark", s => { s.LastNote = lisbon; s.Section = personal; });
            Draw(win, "sections.png");
        }
        {
            // search: the drop-down, drawn over the window where it would open
            var win = Window("dark");
            win.Width = w;
            var frame = (FrameworkElement)win.Content;
            win.Content = null;
            var card = win.View.SearchCard;
            win.View.DetachSearchCard();
            var layers = new Grid();
            layers.Children.Add(frame);
            var holder = new Border { Child = card, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 34, 0, 0) };
            layers.Children.Add(holder);
            var skin = Skin(layers);
            using (Host(skin, w, h))
            {
                Pump(400);
                win.FitTitleBar();
                win.View.SearchBox.Text = "printer";
                Pump(500);
                Save(skin, Path.Combine(dir, "search.png"));
            }
            win.Sync.Dispose();
        }
        {
            var win = Window("dark", s => { s.Focus = true; s.LastNote = lisbon; s.LineNumbers = false; });
            Draw(win, "writing.png", 760, 420);
        }
        {
            App.SetTheme("dark");
            var mw = new MarkupWindow(images, pic, BrandIcon.Image);
            mw.SetTool("blur");
            var c = (FrameworkElement)mw.Content;
            mw.Content = null;
            var skin = Skin(c);
            using (Host(skin, 1140, 760)) { Pump(400); mw.Fit(); Pump(200); Save(skin, Path.Combine(dir, "markup.png")); }
            mw.Close();
        }
        try { Directory.Delete(data, true); } catch { /* temp */ }
        return 0;
    }
}

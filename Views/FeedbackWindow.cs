using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using pxdNotepad.Data;
using pxdStandard;

namespace pxdNotepad.Views;

/// <summary>
/// Send feedback (pxd App Standard rule 7): report a problem, ask a question or suggest an idea, in pxd Notepad's own
/// look. The ticket itself is made by pxdFeedbackCore, the same as from the other pxd apps. One window at a time.
/// </summary>
public sealed class FeedbackWindow : Window
{
    public const string AppName = "pxd Notepad";
    private static FeedbackWindow? _open;

    private readonly AppSettings _s;
    private readonly ContentControl _host = new();

    public static void Open(Window? owner, AppSettings settings)
    {
        if (_open is not null)
        {
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
            return;
        }
        _open = new FeedbackWindow(owner, settings);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        _open.Activate();
    }

    public FeedbackWindow(Window? owner, AppSettings settings)
    {
        _s = settings;
        Width = 500;
        Height = 660;
        MinWidth = 420;
        MinHeight = 520;
        if (owner is { IsVisible: true }) Owner = owner;
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Chrome.Apply(this, $"Send feedback · {AppName}", _host, BrandIcon.Image, resizable: true);
        _host.Content = Form();
    }

    /// <summary>What goes with a ticket when "Include diagnostic info" is ticked: the settings that shape how it behaves,
    /// never note names, sync keys or passwords.</summary>
    public static string Diagnostics(AppSettings s) => string.Join(Environment.NewLine,
        $"Edition: {(Packaged.IsPackaged ? "Microsoft Store" : "zip")}",
        $"Theme: {s.Theme}, font {s.FontFamily} {s.FontSize}",
        $"Line numbers: {Yes(s.LineNumbers)}, spell check: {Yes(s.SpellCheck)}, focus mode: {Yes(s.Focus)}, pin on top: {Yes(s.PinOnTop)}",
        $"Sidebar: {(s.SidebarOpen ? "open" : "closed")}, daily notes by default: {Yes(s.DailyByDefault)}, short links: {Yes(s.ShortLinks)}",
        $"Sync: {(string.IsNullOrEmpty(s.SyncKey) ? "off" : "on, " + (Uri.TryCreate(s.SyncServer, UriKind.Absolute, out var u) ? u.Host : "custom server"))}",
        $"Update notice: {Yes(s.UpdateNotice)}");

    private static string Yes(bool b) => b ? "on" : "off";

    private static TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        return t;
    }

    private static TextBlock Muted(string text, double size = 12.5)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        return t;
    }

    private UIElement Form()
    {
        var kind = new ComboBox { ItemsSource = pxdFeedbackCore.Kinds.Select(k => k.Label).ToList(), SelectedIndex = 0, MinHeight = 32 };
        var subject = new TextBox { MaxLength = 140, ToolTip = "A few words (optional)" };
        var message = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 8000, Height = 150,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, ToolTip = pxdFeedbackCore.MessageHint,
        };
        var name = new TextBox { MaxLength = 100, ToolTip = "Optional" };
        var email = new TextBox { MaxLength = 200, ToolTip = "Optional, for answers" };
        var include = new CheckBox { Content = pxdFeedbackCore.IncludeLabel, IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        var peek = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11, Height = 140, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var peekButton = new Button { Content = "See what's sent", Padding = new Thickness(10, 3, 10, 3), FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
        peekButton.Click += (_, _) =>
        {
            var show = peek.Visibility != Visibility.Visible;
            peek.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) peek.Text = pxdFeedbackCore.Diagnostics(AppName, () => Diagnostics(_s));
            peekButton.Content = show ? "Hide" : "See what's sent";
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");

        var who = new Grid();
        who.ColumnDefinitions.Add(new ColumnDefinition());
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        who.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel { Children = { Label("Your name"), name } };
        var right = new StackPanel { Children = { Label("Your email (optional, for answers)"), email } };
        Grid.SetColumn(right, 2);
        who.Children.Add(left);
        who.Children.Add(right);

        var line = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 8) };
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        var includeRow = new DockPanel();
        DockPanel.SetDock(peekButton, Dock.Right);
        includeRow.Children.Add(peekButton);
        includeRow.Children.Add(include);

        var panel = new StackPanel
        {
            Children =
            {
                Muted(pxdFeedbackCore.Intro),
                Label("What's it about?"), kind,
                Label("Subject (optional)"), subject,
                Label("Message"), message,
                Muted(pxdFeedbackCore.MessageHint, 11),
                who, line, includeRow, peek,
            },
        };
        var privacy = Muted(pxdFeedbackCore.Privacy, 11);
        privacy.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(privacy);
        panel.Children.Add(error);

        var earlier = pxdFeedbackCore.Load().Tickets.Where(t => t.Link.Length > 0).Take(5).ToList();
        if (earlier.Count > 0)
        {
            panel.Children.Add(Label("Your earlier tickets"));
            var list = new WrapPanel();
            foreach (var t in earlier)
            {
                var b = new Button { Content = $"#{t.Number}", Padding = new Thickness(8, 2, 8, 2), FontSize = 12, Margin = new Thickness(0, 0, 6, 4), ToolTip = t.Subject };
                var link = t.Link;
                b.Click += (_, _) => pxdFeedbackCore.OpenLink(link);
                list.Children.Add(b);
            }
            panel.Children.Add(list);
        }

        var send = new Button { Content = "Send", MinWidth = 96, IsDefault = true };
        send.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        var cancel = new Button { Content = "Cancel", MinWidth = 86, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => Close();
        send.Click += async (_, _) =>
        {
            error.Visibility = Visibility.Collapsed;
            if (message.Text.Trim().Length < 5)
            {
                error.Text = pxdFeedbackCore.TooShort;
                error.Visibility = Visibility.Visible;
                message.Focus();
                return;
            }
            send.IsEnabled = false;
            send.Content = "Sending…";
            try
            {
                var r = pxdFeedbackCore.Make(AppName, kind.SelectedIndex, subject.Text, message.Text, name.Text, email.Text, include.IsChecked == true, () => Diagnostics(_s));
                var sent = await pxdFeedbackCore.SendAsync(r);
                _host.Content = Thanks(sent, r.Email.Length > 0);
            }
            catch (InvalidOperationException ex)
            {
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
                send.IsEnabled = true;
                send.Content = "Send";
            }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { cancel, send } };
        var root = new DockPanel { Margin = new Thickness(20, 14, 20, 16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var scroll = new ScrollViewer { Content = new Border { Padding = new Thickness(0, 0, 12, 0), Child = panel }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.SetResourceReference(FrameworkElement.StyleProperty, "QuietScrollViewer");
        root.Children.Add(scroll);
        Loaded += (_, _) => message.Focus();
        return root;
    }

    private UIElement Thanks(pxdFeedbackCore.Sent sent, bool emailed)
    {
        var title = new TextBlock { Text = pxdFeedbackCore.ThanksTitle, FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        var number = new TextBlock { Text = $"#{sent.Number}", FontSize = 34, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8) };
        number.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var text = Muted(pxdFeedbackCore.ThanksText(emailed));
        text.TextAlignment = TextAlignment.Center;
        var link = new TextBox { Text = sent.Link, IsReadOnly = true, FontSize = 12, Margin = new Thickness(0, 10, 0, 14) };
        var open = new Button { Content = "Open my ticket", MinWidth = 120, Margin = new Thickness(0, 0, 8, 0), IsEnabled = sent.Link.Length > 0 };
        open.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        open.Click += (_, _) => pxdFeedbackCore.OpenLink(sent.Link);
        var close = new Button { Content = "Close", MinWidth = 86, IsCancel = true };
        close.Click += (_, _) => Close();
        return new StackPanel
        {
            Margin = new Thickness(28, 40, 28, 20),
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                title, number, text, link,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { open, close } },
            },
        };
    }
}

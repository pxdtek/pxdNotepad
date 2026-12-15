using System.Windows;
using System.Windows.Controls;
using pxdNotepad.Data;
using pxdStandard;

namespace pxdNotepad.Views;

/// <summary>Settings → About &amp; updates: which version this is, whether there's a newer one, and getting it.</summary>
public sealed partial class SettingsWindow
{
    private TextBlock _updateText = null!;
    private Button _check = null!, _install = null!;
    private UpdateCheck.Result? _found;

    private StackPanel AboutPage()
    {
        var page = Page("About & updates", "");
        page.Children.RemoveAt(1);   // no sentence under this heading
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 4) };
        head.Children.Add(new Image { Source = BrandIcon.Image, Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0) });
        var name = new TextBlock { Text = "pxd Notepad", FontSize = 18, FontWeight = FontWeights.SemiBold };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var version = new TextBlock { Text = $"Version {AppInfo.Text(AppInfo.Version)}{(Packaged.IsPackaged ? "  ·  Microsoft Store" : "")}", Margin = new Thickness(0, 3, 0, 0) };
        version.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, version } });
        page.Children.Add(head);

        page.Children.Add(Label("Updates"));
        _updateText = Note("");
        page.Children.Add(_updateText);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 4) };
        _check = new Button();
        _install = new Button { Content = "Update and restart", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        _install.SetResourceReference(StyleProperty, "AccentButton");
        row.Children.Add(_check);
        row.Children.Add(_install);
        page.Children.Add(row);
        if (Packaged.IsPackaged)
        {
            _updateText.Text = "This copy came from the Microsoft Store, which keeps it up to date by itself.";
            _check.Content = "Check in the Microsoft Store";
            _check.Click += (_, _) => AppInfo.Open(AppInfo.StoreUpdates);
        }
        else
        {
            _updateText.Text = "pxd Notepad checks for a newer version each time it starts and installs it before it opens. You can also check now.";
            _check.Content = "Check for updates";
            _check.Click += async (_, _) => await CheckNow();
            _install.Click += async (_, _) => await InstallNow();
            page.Children.Add(Switch("Tell me when there's a new version while it's open", _s.UpdateNotice, v => { _s.UpdateNotice = v; _s.Save(); if (!v) _view.ShowUpdate(null); }));
            if (_view.Update is { } known) ShowResult(known);
        }

        page.Children.Add(Label("Your notes"));
        page.Children.Add(Note((_s.GetSyncKey() is null ? "Your notes are on this PC only, in " : "Your notes on this PC are in ") + AppPaths.DataDir
            + (Packaged.IsPackaged ? ". They stay there if you uninstall the app." : ".")));
        var folder = new Button { Content = "Open the folder", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        folder.Click += (_, _) => AppInfo.Open(AppPaths.DataDir);
        page.Children.Add(folder);

        page.Children.Add(Label("More"));
        var links = new WrapPanel();
        Button Link(string text, string url)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) => AppInfo.Open(url);
            links.Children.Add(b);
            return b;
        }
        var feedback = new Button { Content = "Send feedback", Margin = new Thickness(0, 0, 8, 8), ToolTip = "Report a problem, ask a question or suggest an idea. You get a ticket to follow." };
        feedback.Click += (_, _) => FeedbackWindow.Open(this, _s);
        links.Children.Add(feedback);
        Link("What's new", AppInfo.Releases);
        Link("Website", AppInfo.Site);
        Link("♥ Support pxd", AppInfo.Support).ToolTip = "pxd Notepad is free. If you'd like to say thanks: " + AppInfo.Support;
        page.Children.Add(links);
        return page;
    }

    internal string UpdateText => _updateText.Text;
    internal bool CanInstall => _install.Visibility == Visibility.Visible;
    internal string CheckLabel => (string)_check.Content;

    internal async Task CheckNow()
    {
        _check.IsEnabled = false;
        _install.Visibility = Visibility.Collapsed;
        _updateText.Text = "Checking…";
        var r = await UpdateCheck.AskAsync(AppInfo.Repo, AppInfo.Asset, AppInfo.Version);
        _check.IsEnabled = true;
        ShowResult(r);
    }

    private void ShowResult(UpdateCheck.Result r)
    {
        _found = r;
        _updateText.Text = r.Answer switch
        {
            UpdateCheck.Answer.Current => $"You have the latest version. (Checked at {DateTime.Now:t})",
            UpdateCheck.Answer.Newer => $"Version {AppInfo.Text(r.Latest!)} is available."
                + (AppInfo.UpdatesItself ? " Updating saves your notes, then closes and reopens pxd Notepad." : " Get it from the download page."),
            _ => "Couldn't check: neither pxdtek.com nor GitHub answered. Are you online, or is something blocking them?",
        };
        _install.Visibility = r.Answer == UpdateCheck.Answer.Newer ? Visibility.Visible : Visibility.Collapsed;
        _install.Content = AppInfo.UpdatesItself ? "Update and restart" : "Open the download page";
        if (r.Answer == UpdateCheck.Answer.Newer) _view.ShowUpdate(r);
        else if (r.Answer == UpdateCheck.Answer.Current) _view.ShowUpdate(null);
    }

    private async Task InstallNow()
    {
        if (_found is not { Answer: UpdateCheck.Answer.Newer, Zip: { } zip } f) return;
        if (!AppInfo.UpdatesItself) { AppInfo.Open(AppInfo.Releases); return; }
        _check.IsEnabled = _install.IsEnabled = false;
        _updateText.Text = $"Downloading version {AppInfo.Text(f.Latest!)}…";
        _view.SaveNow();
        var exe = Environment.ProcessPath!;
        // The new copy starts and waits for this one to close.
        var ok = await Task.Run(() => pxdUpdate.ApplyAsync(zip, f.Sum, Path.GetDirectoryName(exe)!, exe, []));
        if (ok)
        {
            var main = Owner;
            Close();
            main?.Close();
            return;
        }
        _check.IsEnabled = _install.IsEnabled = true;
        _updateText.Text = $"The update couldn't be installed (the download failed, or this folder can't be changed). Nothing was changed: you still have {AppInfo.Text(AppInfo.Version)}.";
    }
}

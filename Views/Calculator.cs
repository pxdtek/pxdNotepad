using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace pxdNotepad.Views;

/// <summary>
/// A small calculator in a little window of its own (it stays where it's dragged to, next time too): type a sum (or click the keys), the answer shows as you
/// type, Enter keeps it for the next sum, and it can go into the note at the caret. Nothing is kept once the app closes.
/// </summary>
public sealed class Calculator : Border
{
    private readonly TextBox _sum = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 18, Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock _answer = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 8, 6), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _history = new();
    private readonly Button _insert;
    private readonly List<(string Sum, string Answer)> _past = [];

    /// <summary>Puts text into the note (null: there's no note to put it in).</summary>
    public Func<string, bool>? Insert { get; set; }
    public event Action? Done;
    /// <summary>Its height changed (a past sum shown or gone): its window fits itself to it.</summary>
    public event Action? Resized;
    private int _shownPast = -1;

    public Calculator()
    {
        Width = 268;
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8);
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(BorderBrushProperty, "Line");
        SetResourceReference(TextElement.ForegroundProperty, "Text");
        _sum.SetResourceReference(Control.ForegroundProperty, "Text");
        _sum.SetResourceReference(TextBoxBase.CaretBrushProperty, "Text");
        _answer.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _sum.TextChanged += (_, _) => Show();
        _sum.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) { Keep(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Escape) { Done?.Invoke(); e.Handled = true; }
        };
        // typing "x" or "*" both mean times, ":" divides: shown the way a calculator writes them
        _sum.PreviewTextInput += (_, e) =>
        {
            var t = e.Text switch { "*" or "x" or "X" => "×", "/" or ":" => "÷", "-" => "−", _ => null };
            if (t is null) return;
            e.Handled = true;
            Type(t);
        };

        var screen = new Border { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8) };
        screen.SetResourceReference(Border.BackgroundProperty, "InputBg");
        screen.SetResourceReference(Border.BorderBrushProperty, "Line");
        var inScreen = new StackPanel();
        inScreen.Children.Add(_history);
        inScreen.Children.Add(_sum);
        inScreen.Children.Add(_answer);
        screen.Child = inScreen;

        var keys = new UniformGrid { Columns = 4 };
        foreach (var k in new[] { "C", "(", ")", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ".", "⌫", "=" })
        {
            var b = new Button { Content = k, Height = 38, Margin = new Thickness(2), FontSize = 16, Padding = new Thickness(0), Focusable = false };
            if (k == "=") b.SetResourceReference(StyleProperty, "AccentButton");
            else if (!char.IsDigit(k[0]) && k != ".") b.SetResourceReference(Control.ForegroundProperty, "Accent");
            b.Click += (_, _) => Press(k);
            keys.Children.Add(b);
        }

        _insert = new Button { Content = "Put in note", Margin = new Thickness(2, 6, 2, 0), Padding = new Thickness(0, 5, 0, 5), Focusable = false, ToolTip = "The answer goes where the caret is in the note" };
        _insert.Click += (_, _) =>
        {
            if (Answer is { } a) Insert?.Invoke(a);   // (it stays open for the next sum)
        };
        var copy = new Button { Content = "Copy", Margin = new Thickness(2, 6, 2, 0), Padding = new Thickness(0, 5, 0, 5), Focusable = false };
        copy.Click += (_, _) =>
        {
            if (Answer is not { } a) return;
            try { Clipboard.SetText(a); } catch { /* busy */ }
        };
        var actions = new UniformGrid { Columns = 2 };
        actions.Children.Add(copy);
        actions.Children.Add(_insert);

        var all = new StackPanel();
        all.Children.Add(screen);
        all.Children.Add(keys);
        all.Children.Add(actions);
        Child = all;
        Show();
    }

    /// <summary>The answer to what's typed (null: not a sum yet, or no answer).</summary>
    public string? Answer => Calc.Evaluate(_sum.Text) is { } v ? Calc.Format(v) : null;

    public string Sum { get => _sum.Text; set { _sum.Text = value; _sum.CaretIndex = value.Length; } }

    public void FocusSum()
    {
        _sum.Focus();
        _sum.CaretIndex = _sum.Text.Length;
    }

    private void Type(string t)
    {
        var at = _sum.SelectionStart;
        _sum.Text = _sum.Text.Remove(at, _sum.SelectionLength).Insert(at, t);
        _sum.CaretIndex = at + t.Length;
    }

    /// <summary>A key on the pad.</summary>
    public void Press(string k)
    {
        switch (k)
        {
            case "C": _sum.Text = ""; break;
            case "⌫":
                var at = _sum.SelectionLength > 0 ? _sum.SelectionStart + _sum.SelectionLength : _sum.CaretIndex;
                if (_sum.SelectionLength > 0) Type("");
                else if (at > 0) { _sum.Text = _sum.Text.Remove(at - 1, 1); _sum.CaretIndex = at - 1; }
                break;
            case "=": Keep(); break;
            default: Type(k); break;
        }
        FocusSum();
    }

    /// <summary>Enter or =: the sum goes up a line with its answer, and the answer is what's typed now (to carry on from).</summary>
    public void Keep()
    {
        if (Answer is not { } a || a == _sum.Text.Trim()) return;
        _past.Add((_sum.Text.Trim(), a));
        if (_past.Count > 3) _past.RemoveAt(0);
        Sum = a;
    }

    private void Show()
    {
        var a = Answer;
        var sum = _sum.Text.Trim();
        _answer.Text = a is null ? sum.Length == 0 ? " " : "…" : "= " + a;
        _insert.IsEnabled = a is not null && Insert is not null;
        var grew = _past.Count != _shownPast;
        _shownPast = _past.Count;
        _history.Children.Clear();
        foreach (var (s, ans) in _past)
        {
            var line = new TextBlock { Text = $"{s} = {ans}", FontSize = 12, Margin = new Thickness(10, 6, 10, 0), TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = Cursors.Hand, ToolTip = "Click to use it again" };
            line.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            line.MouseLeftButtonUp += (_, _) => { Sum = s; FocusSum(); };
            _history.Children.Add(line);
        }
        if (grew) Resized?.Invoke();
    }

    /// <summary>
    /// Its window: a slim title bar to drag it by, and the spot it was left at remembered (the first time it opens
    /// under <paramref name="anchor"/>). Esc or × closes it. Not shown here: the caller shows it.
    /// </summary>
    /// <summary>
    /// Left inside the main window, it goes along when that's moved, keeping its place in it. Anywhere else (or only
    /// partly inside) it stays put.
    /// </summary>
    private static void Follow(Window w, Window owner)
    {
        var was = Bounds(owner);
        owner.LocationChanged += (_, _) =>
        {
            var now = Bounds(owner);
            if (w.IsVisible && Along(was, now.TopLeft, Bounds(w)) is { } to)
            {
                w.Left = to.X;
                w.Top = to.Y;
            }
            was = now;
        };
        owner.SizeChanged += (_, _) => was = Bounds(owner);
        owner.StateChanged += (_, _) => was = Bounds(owner);
        w.Closed += (_, _) => was = Rect.Empty;
    }

    private static Rect Bounds(Window w) => w.WindowState == WindowState.Minimized || double.IsNaN(w.Left) ? Rect.Empty : new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight);

    /// <summary>Where the calculator goes when the main window moves from <paramref name="before"/> to <paramref name="to"/> (null: it stays).</summary>
    public static Point? Along(Rect before, Point to, Rect calc)
    {
        if (before.IsEmpty || calc.IsEmpty) return null;
        var room = Rect.Inflate(before, 1, 1);
        if (!room.Contains(calc)) return null;
        var (dx, dy) = (to.X - before.X, to.Y - before.Y);
        return dx == 0 && dy == 0 ? null : new Point(calc.X + dx, calc.Y + dy);
    }

    public static Window MakeWindow(Window? owner, UIElement? anchor, string sum, Func<string, bool>? insert)
    {
        var calc = new Calculator { Insert = insert, Sum = sum, CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(0) };
        // Its size is worked out here, not left to the window (SizeToContent): with our own title bar that leaves a
        // black band along the right and bottom edges.
        var w = new Window { Owner = owner, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        var bar = pxdStandard.Chrome.Apply(w, "Calculator", calc, BrandIcon.Image, resizable: false);
        bar.SetHeight(28);
        bar.Tint("Accent", "AccentText");   // the color of the section that's shown
        bar.SetButtonWidth(30);
        if (anchor is not null && PresentationSource.FromVisual(anchor) is not null)
        {
            // first time: just under the button that opened it
            var at = anchor.PointToScreen(new Point(0, anchor.RenderSize.Height + 4));
            var scale = PresentationSource.FromVisual(anchor)!.CompositionTarget.TransformToDevice.M11;
            w.Left = at.X / scale;
            w.Top = at.Y / scale;
        }
        void Fit()
        {
            var content = (FrameworkElement)w.Content;
            // (what's inside has changed: everything it's in measures again, not from what it remembers)
            for (DependencyObject? e = calc._history; e is not null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
                (e as UIElement)?.InvalidateMeasure();
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w.Width = Math.Ceiling(content.DesiredSize.Width);
            w.Height = Math.Ceiling(content.DesiredSize.Height);
        }
        Fit();
        calc.Resized += Fit;
        pxdStandard.Chrome.RememberPlacement(w, "calculator");
        Fit();   // (it keeps where it was, not how big: that's always just its keys)
        calc.Done += w.Close;
        if (owner is not null) Follow(w, owner);
        w.Activated += (_, _) => calc.FocusSum();
        return w;
    }
}

/// <summary>
/// Works out a sum: + − × ÷ (or * / -), ^ for powers, % (50% is 0.5; 200 + 10% is 220), brackets, decimals with a dot
/// (commas between thousands are left out). Null when it isn't a whole sum or has no answer (divided by nothing).
/// </summary>
public static class Calc
{
    public static double? Evaluate(string text)
    {
        var s = text.Replace(",", "").Replace(" ", "").Replace("×", "*").Replace("÷", "/").Replace("−", "-").Replace("x", "*").Replace("X", "*");
        if (s.Length == 0 || s.Length > 300) return null;
        var p = new Parser(s);
        try
        {
            var v = p.Sum();
            return p.AtEnd && double.IsFinite(v) ? v : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Up to 12 significant digits, no exponent for everyday sizes, no "-0".</summary>
    public static string Format(double v)
    {
        if (Math.Abs(v) < 1e-12) return "0";
        var r = Math.Round(v, 10);
        if (Math.Abs(r) >= 1e15 || Math.Abs(r) < 1e-6) return v.ToString("G12", CultureInfo.InvariantCulture);
        var t = double.Parse(r.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return t.ToString("0.##########", CultureInfo.InvariantCulture);
    }

    private sealed class Parser(string s)
    {
        private int _i;
        public bool AtEnd => _i == s.Length;
        private char Peek => _i < s.Length ? s[_i] : '\0';

        // sum := term (('+'|'-') term)*   — "+ 10%" and "- 10%" are of what's before them
        public double Sum()
        {
            var v = Term();
            while (Peek is '+' or '-')
            {
                var op = s[_i++];
                var t = Term(out var percent);
                var add = percent ? v * t : t;
                v = op == '+' ? v + add : v - add;
            }
            return v;
        }

        private double Term() => Term(out _);

        // term := power (('*'|'/') power)*
        private double Term(out bool percent)
        {
            var v = Power(out percent);
            while (Peek is '*' or '/')
            {
                var op = s[_i++];
                var r = Power(out _);
                if (op == '/' && r == 0) throw new FormatException();
                v = op == '*' ? v * r : v / r;
                percent = false;
            }
            return v;
        }

        // power := unary ('^' power)?
        private double Power(out bool percent)
        {
            var v = Unary(out percent);
            if (Peek != '^') return v;
            _i++;
            percent = false;
            return Math.Pow(v, Power(out _));
        }

        private double Unary(out bool percent)
        {
            if (Peek == '-') { _i++; return -Unary(out percent); }
            if (Peek == '+') { _i++; return Unary(out percent); }
            var v = Atom();
            percent = false;
            while (Peek == '%') { _i++; v /= 100; percent = true; }
            return v;
        }

        private double Atom()
        {
            if (Peek == '(')
            {
                _i++;
                var v = Sum();
                if (Peek == ')') _i++;
                else if (!AtEnd) throw new FormatException();   // (a bracket left open at the end is closed for you)
                return v;
            }
            var start = _i;
            while (char.IsDigit(Peek) || Peek == '.') _i++;
            if (_i == start || !double.TryParse(s.AsSpan(start, _i - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
                throw new FormatException();
            return n;
        }
    }
}

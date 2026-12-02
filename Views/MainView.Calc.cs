using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace pxdNotepad.Views;

/// <summary>The calculator's way into the note.</summary>
public partial class MainView
{
    internal Button CalcButton { get; private set; } = null!;
    private Window? _calcWindow;

    /// <summary>The calculator's window (one at a time: opening it again brings it up, with a newly selected sum in it).</summary>
    public Calculator OpenCalculator()
    {
        var sum = SelectedSum();
        if (_calcWindow is { IsVisible: true } open)
        {
            var c = (Calculator)open.Tag;
            if (sum.Length > 0) c.Sum = sum;
            open.Activate();
            return c;
        }
        UIElement at = CalcButton.IsVisible ? CalcButton : TitleBox;
        _calcWindow = Calculator.MakeWindow(Owner, at, sum, InsertAnswer);
        _calcWindow.Tag = FindCalc(_calcWindow);
        _calcWindow.Show();
        return (Calculator)_calcWindow.Tag;
    }

    private static Calculator FindCalc(DependencyObject d)
    {
        if (d is Calculator c) return c;
        foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            if (FindCalc(child) is { } found) return found;
        return null!;
    }

    /// <summary>A sum selected in the note ("12 x 3", or "12 x 3 =") to start the calculator with; otherwise "".</summary>
    public string SelectedSum()
    {
        if (Editor.Selection.IsEmpty || (_openId is null && _file is null)) return "";
        var t = Editor.Selection.Text.Trim().TrimEnd('=').Trim();
        return t.Length is > 0 and < 200 && !t.Contains('\n') && Calc.Evaluate(t) is not null ? t : "";
    }

    /// <summary>
    /// The calculator's answer, at the caret. With text selected it goes after it, as " = answer" (so a selected sum
    /// gets its answer next to it). False when there's no note to put it in.
    /// </summary>
    public bool InsertAnswer(string answer)
    {
        if ((_openId is null && _file is null) || Editor.IsReadOnly) return false;
        Editor.BeginChange();
        try
        {
            var text = answer;
            if (!Editor.Selection.IsEmpty)
            {
                var end = Editor.Selection.End;
                Editor.Selection.Select(end, end);
                text = " = " + answer;
            }
            Editor.Selection.Text = text;
            var after = Editor.Selection.End;
            Editor.Selection.Select(after, after);
        }
        finally
        {
            Editor.EndChange();
        }
        MarkDirty();
        Editor.Focus();
        return true;
    }
}

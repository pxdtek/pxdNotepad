using System.Diagnostics;

namespace pxdNotepad;

/// <summary>Timings of the steps of starting up, for the benchmark only (in other builds the calls compile away).</summary>
public static class Marks
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double _last;
    public static readonly List<(string What, double Ms)> List = [];

    [Conditional("BENCH")]
    public static void Mark(string what)
    {
        var now = Clock.Elapsed.TotalMilliseconds;
        List.Add((what, now - _last));
        _last = now;
    }

    [Conditional("BENCH")]
    public static void Reset()
    {
        List.Clear();
        _last = Clock.Elapsed.TotalMilliseconds;
    }
}

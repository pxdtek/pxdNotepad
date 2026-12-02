using System.Diagnostics;

namespace pxdVim;

/// <summary>
/// Git, as the editor shows it: the branch in the status line, and marks beside the lines changed since the last
/// commit (as gitsigns does). Reads .git itself for the branch; asks git for the committed file once, in the background.
/// </summary>
public static class Git
{
    /// <summary>The repository's .git folder for a file, or null.</summary>
    public static string? GitDir(string path)
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        for (var d = dir is null ? null : new DirectoryInfo(dir); d is not null; d = d.Parent)
        {
            var g = System.IO.Path.Combine(d.FullName, ".git");
            if (Directory.Exists(g)) return g;
            if (File.Exists(g))
            {
                // a worktree or submodule: "gitdir: <path>"
                try
                {
                    var line = File.ReadAllText(g).Trim();
                    if (line.StartsWith("gitdir:")) { var p = line[7..].Trim(); return System.IO.Path.GetFullPath(System.IO.Path.Combine(d.FullName, p)); }
                }
                catch { }
                return null;
            }
        }
        return null;
    }

    /// <summary>The checked-out branch (or a short commit id), from .git/HEAD.</summary>
    public static string? Branch(string path)
    {
        try
        {
            if (GitDir(path) is not { } g) return null;
            var head = File.ReadAllText(System.IO.Path.Combine(g, "HEAD")).Trim();
            return head.StartsWith("ref: refs/heads/") ? head[16..] : head.Length >= 7 ? head[..7] : null;
        }
        catch { return null; }
    }

    /// <summary>The file as it is in the last commit (null when it isn't in git, or git isn't there).</summary>
    public static string[]? Committed(string path)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
            var psi = new ProcessStartInfo("git")
            {
                WorkingDirectory = dir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = new System.Text.UTF8Encoding(false),
            };
            foreach (var a in new[] { "-c", "core.quotepath=off", "show", "HEAD:./" + System.IO.Path.GetFileName(path) }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            var text = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } return null; }
            if (p.ExitCode != 0) return null;
            var s = text.Result.Replace("\r\n", "\n");
            if (s.EndsWith('\n')) s = s[..^1];
            return s.Split('\n');
        }
        catch { return null; }
    }

    /// <summary>
    /// Marks for the lines as they are now against the committed ones: '+' added, '~' changed, '_' lines taken out
    /// just below this one ('‾' when they were at the very top).
    /// </summary>
    public static Dictionary<int, char> Signs(string[] old, IReadOnlyList<string> now)
    {
        var signs = new Dictionary<int, char>();
        var start = 0;
        while (start < old.Length && start < now.Count && old[start] == now[start]) start++;
        var endOld = old.Length;
        var endNew = now.Count;
        while (endOld > start && endNew > start && old[endOld - 1] == now[endNew - 1]) { endOld--; endNew--; }
        var n = endOld - start;
        var m = endNew - start;
        if (n == 0 && m == 0) return signs;
        // the middle: line-by-line longest common run, while that's small enough to be quick
        var ops = new List<char>();   // '=' same, '-' only in the old, '+' only in the new
        if ((long)n * m <= 1_500_000)
        {
            var lcs = new ushort[(n + 1) * (m + 1)];
            for (var a = n - 1; a >= 0; a--)
                for (var b = m - 1; b >= 0; b--)
                    lcs[a * (m + 1) + b] = old[start + a] == now[start + b]
                        ? (ushort)Math.Min(ushort.MaxValue, lcs[(a + 1) * (m + 1) + b + 1] + 1)
                        : Math.Max(lcs[(a + 1) * (m + 1) + b], lcs[a * (m + 1) + b + 1]);
            int i = 0, j = 0;
            while (i < n || j < m)
            {
                if (i < n && j < m && old[start + i] == now[start + j]) { ops.Add('='); i++; j++; }
                else if (j < m && (i >= n || lcs[i * (m + 1) + j + 1] >= lcs[(i + 1) * (m + 1) + j])) { ops.Add('+'); j++; }
                else { ops.Add('-'); i++; }
            }
        }
        else
        {
            for (var a = 0; a < n; a++) ops.Add('-');
            for (var b = 0; b < m; b++) ops.Add('+');
        }
        // runs of taken-out and added lines next to each other are changed lines
        var row = start;
        for (var k = 0; k < ops.Count;)
        {
            if (ops[k] == '=') { row++; k++; continue; }
            int del = 0, add = 0;
            while (k < ops.Count && ops[k] != '=') { if (ops[k] == '-') del++; else add++; k++; }
            var changed = Math.Min(del, add);
            for (var r = 0; r < add; r++) signs[row + r] = r < changed ? '~' : '+';
            if (del > add)
            {
                if (row + add - 1 >= 0) signs[row + add - 1] = add > 0 ? '~' : '_';
                else signs[0] = '‾';
            }
            row += add;
        }
        return signs;
    }
}

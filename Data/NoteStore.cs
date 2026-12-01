using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace pxdNotepad.Data;

public sealed record Category(string Id, string? Parent, string Name, double Sort, string Tags = "", bool Section = false);

/// <summary>A tab above the notes list. <see cref="Id"/> is its top folder's id; null is the first section (everything outside the others).</summary>
/// <see cref="Color"/>: the accent color given to it ("#RRGGBB"), or "".
public sealed record Section(string? Id, string Name, double Sort, string Color = "");

/// <summary>Which notes a search covers: those in these folders, or (<see cref="Except"/>) those in none of them.</summary>
public sealed record SearchScope(IReadOnlyCollection<string> Cats, bool Except);

public sealed record NoteRow(string Id, string? Cat, string Title, string Preview, long Updated, bool Trashed, string Tags = "");

public sealed record NoteFull(string Id, string? Cat, string Title, string Doc, string Body, long Updated, bool Trashed, long Ver);

/// <summary>A search result. <see cref="Tab"/>: the name of the tab the words were found in (notes with tabs only).</summary>
public sealed record SearchHit(string Id, string? Cat, string Title, string Snippet, long Updated, string Tags = "", string Tab = "");

/// <summary>Notes and categories, on the UI thread's connection. Every change marks the row dirty for sync.</summary>
public sealed class NoteStore : IDisposable
{
    private readonly SqliteConnection _c;

    public NoteStore(string? path = null) => _c = Db.Open(path);
    public SqliteConnection Connection => _c;
    public void Dispose()
    {
        Tidy();
        _c.Dispose();
    }

    /// <summary>
    /// On close: when a good part of the notes file is empty pages (left by deleted notes and pictures), it's
    /// rewritten without them. Skipped if anything is busy. (No ANALYZE / PRAGMA optimize: its statistics steer the
    /// search query onto a far slower plan.)
    /// </summary>
    public void Tidy()
    {
        try
        {
            Db.Exec(_c, "PRAGMA busy_timeout=250");
            var pages = Convert.ToInt64(Db.Scalar(_c, "PRAGMA page_count") ?? 0L);
            var free = Convert.ToInt64(Db.Scalar(_c, "PRAGMA freelist_count") ?? 0L);
            if (free > 64 && free * 5 > pages) Db.Exec(_c, "VACUUM");
        }
        catch
        {
            /* in use (sync): next time */
        }
        // Everything into the one file (the search and sync connections are still open, so closing this one wouldn't):
        // a copy of notes.db taken while the app is closed then has the latest edits too.
        try { Db.Exec(_c, "PRAGMA wal_checkpoint(TRUNCATE)"); } catch { /* in use: they're safe in the log */ }
    }

    /// <summary>Raised after anything here changes a row (sync waits a moment, then sends it).</summary>
    public event Action? Changed;

    private void Touch() => Changed?.Invoke();

    // ── categories ──

    public List<Category> Categories()
    {
        var list = new List<Category>();
        using var cmd = Db.Cmd(_c, "SELECT id, parent, name, sort, tags, sec FROM categories WHERE deleted=0 ORDER BY sort, name COLLATE NOCASE");
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new Category(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetString(4), r.GetInt64(5) == 1));
        return list;
    }

    // ── sections ──
    //
    // A section is a top-level folder with sec=1, shown as a tab instead of as a folder; what's in it is an ordinary
    // folder tree, so a PC with an older version shows it as a folder and nothing there can lose its place. The first
    // section is everything outside the others. Its name and place in the row are kept in one record with a fixed id,
    // marked deleted so older versions don't show it as a folder.

    public const string MainRecord = "00000000000000000000000000000001";
    public const string MainName = "Notes";

    /// <summary>The sections, in tab order (always at least the first one).</summary>
    public List<Section> Sections()
    {
        var list = new List<Section>();
        using (var cmd = Db.Cmd(_c, "SELECT name, sort FROM categories WHERE id=$id", ("$id", MainRecord)))
        using (var r = cmd.ExecuteReader())
            list.Add(r.Read() ? new Section(null, r.GetString(0), r.GetDouble(1)) : new Section(null, MainName, -1));
        var cats = Categories();
        var known = cats.Select(c => c.Id).ToHashSet();
        list.AddRange(cats.Where(c => IsSection(c, known)).Select(c => new Section(c.Id, c.Name, c.Sort)));
        for (var i = 0; i < list.Count; i++)
            if (Db.Scalar(_c, "SELECT name FROM categories WHERE id=$id", ("$id", ColorRecord(list[i].Id))) is string { Length: > 0 } color)
                list[i] = list[i] with { Color = color };
        return [.. list.OrderBy(s => s.Sort).ThenBy(s => s.Id is not null).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Only at the top level (an older version may have moved it into a folder: then it's a folder like any other).</summary>
    public static bool IsSection(Category c, IReadOnlySet<string> known) => c.Section && (c.Parent is null || !known.Contains(c.Parent));

    /// <summary>
    /// A section's color is a record of its own (like the first section's name: marked deleted, so nothing shows it as a
    /// folder), with the color where the name goes. So a PC with an older version, which only knows names, keeps it and
    /// passes it on; a column of its own there would be lost.
    /// </summary>
    public static string ColorRecord(string? section) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("section color " + (section ?? MainRecord))))[..32];

    /// <summary>Gives a section an accent color ("#RRGGBB"); "" goes back to the automatic one.</summary>
    public void SetSectionColor(string? id, string color)
    {
        Db.Exec(_c, """
            INSERT INTO categories(id,parent,name,sort,updated,deleted,sec) VALUES($id,NULL,$n,0,$u,1,2)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name, updated=excluded.updated, dirty=1, ver=categories.ver+1
            """, ("$id", ColorRecord(id)), ("$n", color), ("$u", Db.Now()));
        Touch();
    }

    public string AddSection(string name)
    {
        var id = Db.NewId();
        Db.Exec(_c, "INSERT INTO categories(id,parent,name,sort,updated,sec) VALUES($id,NULL,$n,$s,$u,1)",
            ("$id", id), ("$n", name.Trim()), ("$s", Sections().Max(s => s.Sort) + 1), ("$u", Db.Now()));
        Touch();
        return id;
    }

    public void RenameSection(string? id, string name)
    {
        if (id is not null) { RenameCategory(id, name); return; }
        SetMain(name.Trim(), Sections().First(s => s.Id is null).Sort);
        Touch();
    }

    private void SetMain(string name, double sort) =>
        Db.Exec(_c, """
            INSERT INTO categories(id,parent,name,sort,updated,deleted,sec) VALUES($id,NULL,$n,$s,$u,1,2)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name, sort=excluded.sort, updated=excluded.updated, dirty=1, ver=categories.ver+1
            """, ("$id", MainRecord), ("$n", name), ("$s", sort), ("$u", Db.Now()));

    /// <summary>Moves a section one place left (-1) or right (+1) in the row.</summary>
    public void MoveSection(string? id, int by)
    {
        var list = Sections();
        var i = list.FindIndex(s => s.Id == id);
        var j = i + by;
        if (i < 0 || j < 0 || j >= list.Count) return;
        (list[i], list[j]) = (list[j], list[i]);
        using var tx = _c.BeginTransaction();
        for (var k = 0; k < list.Count; k++)
        {
            if (list[k].Sort == k) continue;
            if (list[k].Id is null) SetMain(list[k].Name, k);
            else Db.Exec(_c, "UPDATE categories SET sort=$s, updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", list[k].Id), ("$s", (double)k), ("$u", Db.Now()));
        }
        tx.Commit();
        Touch();
    }

    /// <summary>A folder becomes a section of its own (with everything in it), or a section goes back to being a folder in the first one.</summary>
    public void SetSection(string id, bool on)
    {
        var sort = on ? Sections().Max(s => s.Sort) + 1 : 0.0;
        Db.Exec(_c, "UPDATE categories SET sec=$on, parent=NULL, sort=$s, updated=$u, dirty=1, ver=ver+1 WHERE id=$id",
            ("$id", id), ("$on", on ? 1 : 0), ("$s", sort), ("$u", Db.Now()));
        Touch();
    }

    public Category AddCategory(string name, string? parent)
    {
        var sort = Convert.ToDouble(Db.Scalar(_c, "SELECT COALESCE(MAX(sort),0)+1 FROM categories WHERE deleted=0 AND parent IS $p", ("$p", parent)) ?? 1.0);
        var c = new Category(Db.NewId(), parent, name.Trim(), sort);
        Db.Exec(_c, "INSERT INTO categories(id,parent,name,sort,updated) VALUES($id,$p,$n,$s,$u)",
            ("$id", c.Id), ("$p", parent), ("$n", c.Name), ("$s", sort), ("$u", Db.Now()));
        Touch();
        return c;
    }

    public void RenameCategory(string id, string name)
    {
        Db.Exec(_c, "UPDATE categories SET name=$n, updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", id), ("$n", name.Trim()), ("$u", Db.Now()));
        Touch();
    }

    /// <summary>False when that would put a category inside itself.</summary>
    public bool MoveCategory(string id, string? newParent)
    {
        for (var p = newParent; p is not null; p = Db.Scalar(_c, "SELECT parent FROM categories WHERE id=$id", ("$id", p)) as string)
            if (p == id) return false;
        var sort = Convert.ToDouble(Db.Scalar(_c, "SELECT COALESCE(MAX(sort),0)+1 FROM categories WHERE deleted=0 AND parent IS $p", ("$p", newParent)) ?? 1.0);
        Db.Exec(_c, "UPDATE categories SET parent=$p, sort=$s, updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", id), ("$p", newParent), ("$s", sort), ("$u", Db.Now()));
        Touch();
        return true;
    }

    /// <summary>Removes a category; its notes and sub-categories move up to its parent.</summary>
    public void DeleteCategory(string id)
    {
        var parent = Db.Scalar(_c, "SELECT parent FROM categories WHERE id=$id", ("$id", id)) as string;
        var now = Db.Now();
        using var tx = _c.BeginTransaction();
        Db.Exec(_c, "UPDATE categories SET parent=$p, updated=$u, dirty=1, ver=ver+1 WHERE parent=$id AND deleted=0", ("$id", id), ("$p", parent), ("$u", now));
        Db.Exec(_c, "UPDATE notes SET cat=$p, updated=$u, dirty=1, ver=ver+1 WHERE cat=$id", ("$id", id), ("$p", parent), ("$u", now));
        Db.Exec(_c, "UPDATE categories SET deleted=1, updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", id), ("$u", now));
        tx.Commit();
        Touch();
    }

    // ── notes ──

    /// <summary>Note counts per category (null key: unfiled), trash not counted.</summary>
    public Dictionary<string, int> Counts(out int all, out int unfiled, out int trash)
    {
        var d = new Dictionary<string, int>();
        all = unfiled = trash = 0;
        using var cmd = Db.Cmd(_c, "SELECT cat, trashed<>0, COUNT(*) FROM notes WHERE purged=0 GROUP BY cat, trashed<>0");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var n = r.GetInt32(2);
            if (r.GetBoolean(1)) { trash += n; continue; }
            all += n;
            if (r.IsDBNull(0)) unfiled += n;
            else d[r.GetString(0)] = d.GetValueOrDefault(r.GetString(0)) + n;
        }
        return d;
    }

    /// <summary>Notes in these categories (null: all notes; empty set + unfiled: notes with no category), newest first.</summary>
    public List<NoteRow> Notes(IReadOnlyCollection<string>? cats, bool unfiled = false, bool trash = false)
    {
        var sql = new StringBuilder("SELECT id, cat, title, substr(body,1,200), updated, trashed, tags FROM notes WHERE purged=0 AND ");
        sql.Append(trash ? "trashed<>0" : "trashed=0");
        var args = new List<(string, object?)>();
        if (!trash)
        {
            if (unfiled) sql.Append(" AND cat IS NULL");
            else if (cats is not null)
            {
                sql.Append(" AND cat IN (");
                var i = 0;
                foreach (var c in cats)
                {
                    if (i > 0) sql.Append(',');
                    sql.Append("$c").Append(i);
                    args.Add(("$c" + i, c));
                    i++;
                }
                if (i == 0) sql.Append("''");
                sql.Append(')');
            }
        }
        sql.Append(" ORDER BY updated DESC");
        var list = new List<NoteRow>();
        using var cmd = Db.Cmd(_c, sql.ToString(), [.. args]);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new NoteRow(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), Preview(r.GetString(3)), r.GetInt64(4), r.GetInt64(5) != 0, r.GetString(6)));
        return list;
    }

    public static string Preview(string body)
    {
        var sb = new StringBuilder(Math.Min(body.Length, 160));
        var space = false;
        foreach (var ch in body)
        {
            if (char.IsWhiteSpace(ch) || ch == SearchEngine.TabMark) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(ch);
            if (sb.Length >= 150) break;
        }
        return sb.ToString();
    }

    public NoteFull? Load(string id)
    {
        using var cmd = Db.Cmd(_c, "SELECT id, cat, title, doc, body, updated, trashed, ver FROM notes WHERE id=$id AND purged=0", ("$id", id));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new NoteFull(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetInt64(6) != 0, r.GetInt64(7));
    }

    public long Version(string id) => Convert.ToInt64(Db.Scalar(_c, "SELECT ver FROM notes WHERE id=$id", ("$id", id)) ?? -1L);

    public string NewNote(string? cat, string title = "", string doc = "", string body = "")
    {
        var id = Db.NewId();
        var now = Db.Now();
        Db.Exec(_c, "INSERT INTO notes(id,cat,title,body,doc,created,updated) VALUES($id,$c,$t,$b,$d,$n,$n)",
            ("$id", id), ("$c", cat), ("$t", title), ("$b", body), ("$d", doc), ("$n", now));
        Touch();
        return id;
    }

    /// <summary>Saves the editor's copy; returns the note's new local version.</summary>
    public long Save(string id, string title, string doc, string body)
    {
        Db.Exec(_c, "UPDATE notes SET title=$t, doc=$d, body=$b, updated=$u, dirty=1, ver=ver+1 WHERE id=$id",
            ("$id", id), ("$t", title), ("$d", doc), ("$b", body), ("$u", Db.Now()));
        Touch();
        return Version(id);
    }

    public void MoveNote(string id, string? cat)
    {
        Db.Exec(_c, "UPDATE notes SET cat=$c, updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", id), ("$c", cat), ("$u", Db.Now()));
        Touch();
    }

    public void Trash(string id, bool trashed)
    {
        Db.Exec(_c, "UPDATE notes SET trashed=$t, updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", id), ("$t", trashed ? Db.Now() : 0L), ("$u", Db.Now()));
        Touch();
    }

    /// <summary>Gone for good: the text is wiped, a small tombstone stays so other PCs drop it too.</summary>
    public void Purge(string id)
    {
        Db.Exec(_c, "UPDATE notes SET purged=1, title='', body='', doc='', updated=$u, dirty=1, ver=ver+1 WHERE id=$id", ("$id", id), ("$u", Db.Now()));
        Touch();
    }

    public sealed record Usage(long FileBytes, int Notes, int Trashed, int Folders, int Tags, int Pictures, long PictureBytes, long NoteBytes = 0);

    /// <summary>How much this PC is keeping: the notes file (with its write-ahead log) and what's in it.</summary>
    public Usage StorageUsage()
    {
        try { Db.Exec(_c, "PRAGMA wal_checkpoint(TRUNCATE)"); } catch { /* busy (sync): the log is counted as it is */ }
        long file = 0;
        foreach (var f in new[] { AppPaths.Database, AppPaths.Database + "-wal", AppPaths.Database + "-shm" })
            try { if (File.Exists(f)) file += new FileInfo(f).Length; } catch { /* in use: skip */ }
        int Count(string sql) => Convert.ToInt32(Db.Scalar(_c, sql) ?? 0);
        return new Usage(file,
            Count("SELECT COUNT(*) FROM notes WHERE purged=0 AND trashed=0"),
            Count("SELECT COUNT(*) FROM notes WHERE purged=0 AND trashed<>0"),
            Count("SELECT COUNT(*) FROM categories WHERE deleted=0 AND sec=0"),
            Count("SELECT COUNT(*) FROM tags WHERE deleted=0"),
            Count("SELECT COUNT(*) FROM images"),
            Convert.ToInt64(Db.Scalar(_c, "SELECT COALESCE(SUM(COALESCE(length(orig),0) + COALESCE(length(flat),0)),0) FROM images") ?? 0L),
            Convert.ToInt64(Db.Scalar(_c, "SELECT COALESCE(SUM(length(title) + length(body) + length(doc)),0) FROM notes WHERE purged=0") ?? 0L));
    }

    /// <summary>How many notes there were each day a note was made (from their creation dates), up to today.</summary>
    public List<(DateTime Day, double Count)> NotesOverTime()
    {
        var days = new SortedDictionary<DateTime, int>();
        using (var cmd = Db.Cmd(_c, "SELECT created FROM notes WHERE purged=0"))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var d = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(0)).LocalDateTime.Date;
                days[d] = days.GetValueOrDefault(d) + 1;
            }
        var list = new List<(DateTime, double)>();
        var total = 0;
        foreach (var (d, n) in days) { total += n; list.Add((d, total)); }
        if (list.Count > 0 && list[^1].Item1 < DateTime.Today) list.Add((DateTime.Today, total));
        return list;
    }

    /// <summary>Notes today's size of the notes file (once a day is enough; kept for 400 days) for the growth chart.</summary>
    public void RecordUsage()
    {
        var hist = UsageHistory().ToDictionary(p => p.Day, p => p.Bytes);
        hist[DateTime.Today] = StorageUsage().FileBytes;
        var keep = hist.OrderBy(p => p.Key).TakeLast(400).Select(p => $"{p.Key:yyyy-MM-dd}={p.Value}");
        Db.SetMeta(_c, "usage.history", string.Join(';', keep));
    }

    public List<(DateTime Day, double Bytes)> UsageHistory()
    {
        var list = new List<(DateTime, double)>();
        foreach (var part in (Db.Meta(_c, "usage.history") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=');
            if (kv.Length == 2 && DateTime.TryParseExact(kv[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && long.TryParse(kv[1], out var b))
                list.Add((d, b));
        }
        return list.OrderBy(p => p.Item1).ToList();
    }

    /// <summary>"942 KB", "1.4 MB", "2.1 GB".</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1048576.0:0.#} MB",
        _ => $"{bytes / 1073741824.0:0.##} GB",
    };

    /// <summary>Deletes trashed notes for good: these ones (a section's Trash), or all of them.</summary>
    public int EmptyTrash(IReadOnlyCollection<string>? ids = null)
    {
        using var cmd = Db.Cmd(_c, "UPDATE notes SET purged=1, title='', body='', doc='', updated=$u, dirty=1, ver=ver+1 WHERE trashed<>0 AND purged=0"
            + (ids is null ? "" : " AND id IN (SELECT value FROM json_each($ids))"), ("$u", Db.Now()));
        if (ids is not null) cmd.Parameters.AddWithValue("$ids", System.Text.Json.JsonSerializer.Serialize(ids));
        var n = cmd.ExecuteNonQuery();
        if (n > 0) Touch();
        return n;
    }
}

/// <summary>
/// Search, on its own connection and thread. Words of 3+ characters go through the trigram index; shorter ones are
/// checked with LIKE on the notes the index already narrowed down (or all notes when every word is short).
/// </summary>
public sealed class SearchEngine : IDisposable
{
    private readonly SqliteConnection _c;
    private readonly object _gate = new();

    public SearchEngine(string? path = null) => _c = Db.Open(path);
    public void Dispose() { lock (_gate) _c.Dispose(); }

    public static string[] Terms(string query) =>
        query.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();

    public List<SearchHit> Search(string query, int limit, out double ms, SearchScope? scope = null)
    {
        var sw = Stopwatch.StartNew();
        var terms = Terms(query);
        var hits = new List<SearchHit>();
        if (terms.Length == 0) { ms = 0; return hits; }
        var longs = terms.Where(t => t.Length >= 3).ToArray();
        var shorts = terms.Where(t => t.Length < 3).ToArray();
        var args = new List<(string, object?)>();
        var sql = new StringBuilder();
        // Title hits first, then the index's own ranking (bm25, title weighted), then newest.
        var best = terms.OrderByDescending(t => t.Length).First();
        args.Add(("$best", "%" + Escape(best) + "%"));
        if (longs.Length > 0)
        {
            sql.Append("SELECT n.id, n.cat, n.title, n.body, n.updated, n.tags, CASE WHEN instr(n.body, char(30)) > 0 THEN n.doc END FROM notes_fts f JOIN notes n ON n.rid=f.rowid WHERE notes_fts MATCH $q AND n.trashed=0 AND n.purged=0");
            args.Add(("$q", string.Join(' ', longs.Select(t => "\"" + t.Replace("\"", "\"\"") + "\""))));
        }
        else
            sql.Append("SELECT n.id, n.cat, n.title, n.body, n.updated, n.tags, CASE WHEN instr(n.body, char(30)) > 0 THEN n.doc END FROM notes n WHERE n.trashed=0 AND n.purged=0");
        if (scope is not null)
        {
            // The + keeps SQLite from starting from the folder index instead of the words (far slower).
            sql.Append(scope.Except
                ? " AND (n.cat IS NULL OR +n.cat NOT IN (SELECT value FROM json_each($cats)))"
                : " AND +n.cat IN (SELECT value FROM json_each($cats))");
            args.Add(("$cats", System.Text.Json.JsonSerializer.Serialize(scope.Cats)));
        }
        for (var i = 0; i < shorts.Length; i++)
        {
            sql.Append($" AND (n.title LIKE $s{i} ESCAPE '\\' OR n.body LIKE $s{i} ESCAPE '\\' OR n.tagtext LIKE $s{i} ESCAPE '\\')");
            args.Add(($"$s{i}", "%" + Escape(shorts[i]) + "%"));
        }
        sql.Append(longs.Length > 0
            ? " ORDER BY (n.title LIKE $best ESCAPE '\\' OR n.tagtext LIKE $best ESCAPE '\\') DESC, bm25(notes_fts, 8.0, 1.0, 6.0), n.updated DESC"
            : " ORDER BY (n.title LIKE $best ESCAPE '\\' OR n.tagtext LIKE $best ESCAPE '\\') DESC, n.updated DESC");
        sql.Append(" LIMIT $lim");
        args.Add(("$lim", limit));

        lock (_gate)
        {
            using var cmd = Db.Cmd(_c, sql.ToString(), [.. args]);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var (tab, snippet) = SnippetInTab(r.GetString(3), r.IsDBNull(6) ? null : r.GetString(6), terms);
                hits.Add(new SearchHit(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), snippet, r.GetInt64(4), r.GetString(5), tab));
            }
        }
        ms = sw.Elapsed.TotalMilliseconds;
        return hits;
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>About 150 characters of the text around the first match, on one line.</summary>
    /// <summary>Between tabs in a note's search text (never shown, never matched by a word).</summary>
    public const char TabMark = '\u001E';

    /// <summary>
    /// For a note with tabs: the tab the words were found in, and a snippet from that tab only. A note without tabs (or
    /// one found by its title or tags) gets no tab name.
    /// </summary>
    public static (string Tab, string Snippet) SnippetInTab(string body, string? doc, string[] terms)
    {
        if (doc is null || body.IndexOf(TabMark) < 0) return ("", Snippet(body, terms));
        var parts = body.Split(TabMark);
        foreach (var t in terms.OrderByDescending(t => t.Length))
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].Contains(t, StringComparison.OrdinalIgnoreCase))
                {
                    var names = TabNames(doc);
                    return (i < names.Count ? names[i] : $"Tab {i + 1}", Snippet(parts[i].Trim(), terms));
                }
        return ("", Snippet(parts[0].Trim(), terms));
    }

    /// <summary>The tabs' names from a note's saved JSON ({"tabs":[{"n":…},…]}).</summary>
    public static List<string> TabNames(string doc)
    {
        var names = new List<string>();
        try
        {
            using var d = System.Text.Json.JsonDocument.Parse(doc);
            if (d.RootElement.TryGetProperty("tabs", out var tabs))
                foreach (var t in tabs.EnumerateArray())
                    names.Add(t.TryGetProperty("n", out var n) ? n.GetString() ?? "" : "");
        }
        catch (System.Text.Json.JsonException)
        {
            /* no names */
        }
        return names;
    }

    public static string Snippet(string body, string[] terms)
    {
        var at = -1;
        foreach (var t in terms.OrderByDescending(t => t.Length))
        {
            at = body.IndexOf(t, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) break;
        }
        if (at < 0) return NoteStore.Preview(body);
        var start = Math.Max(0, at - 50);
        while (start > 0 && start > at - 70 && !char.IsWhiteSpace(body[start - 1])) start--;
        var piece = body.Substring(start, Math.Min(body.Length - start, 220));
        var p = NoteStore.Preview(piece);
        return start > 0 ? "…" + p : p;
    }
}

// pxd App Standard: Send feedback for pxd apps that aren't Avalonia (WPF, WinForms): everything but the window.
// Each such app draws its own window in its own look and uses this for the rest, so a ticket is the same as one
// from pxdFeedback.cs (Avalonia):
// - pxdFeedbackCore.Configure(dataDir, version) once; then Diagnostics, SendAsync and Load (earlier tickets).
// - Tickets go to pxd support (pxdtek.com/api/support/tickets) with X-Pax: 1 and X-Pxd-App: 1; the answer is a ticket
//   number and a link, remembered with a random install id in feedback.json in the data folder.
// - Redacted(json) hides values whose key looks like a key, token or password, for settings in diagnostics.
// - SelfTest sends a ticket to a stand-in desk on 127.0.0.1 (no network) and checks what arrived.
// - PXD_FEEDBACK_URL overrides where tickets go (tests). JSON is source-generated: safe for trimming and AOT.
// Canonical copy: lives in github.com/pxdtek/pxdToolkit docs/standard; apps copy it unchanged.

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace pxdStandard;

public static class pxdFeedbackCore
{
    public const string DefaultEndpoint = "https://pxdtek.com/api/support/tickets";
    public static string Endpoint => Environment.GetEnvironmentVariable("PXD_FEEDBACK_URL") is { Length: > 0 } u ? u : DefaultEndpoint;

    public static readonly (string Key, string Label)[] Kinds =
    [
        ("bug", "Something's not working"), ("idea", "An idea or feature request"), ("question", "A question"), ("other", "Something else"),
    ];

    public const string Intro = "Report a problem, ask a question or suggest something. It goes straight to the developer, and you get a ticket to follow.";
    public const string Privacy = "Sent securely to pxd support. Your email is only used to answer you.";
    public const string IncludeLabel = "Include diagnostic info (app version, system and settings)";
    public const string MessageHint = "What happened, what you expected, and the steps to see it again";
    public const string TooShort = "Please say a little about what happened or what you'd like.";

    public sealed record Request(string App, string AppVersion, string Os, string Kind, string Subject, string Message, string Name, string Email, string Diagnostics, string Install);
    public sealed record Sent(int Number, string Link);

    public static string DataDir { get; private set; } = "";
    private static Version _version = new(0, 0, 0);

    /// <summary>Call once at start-up: where feedback.json goes (the app's own data folder) and this copy's version.</summary>
    public static void Configure(string dataDir, Version version)
    {
        DataDir = dataDir;
        _version = version;
    }

    public static string AppVersion() => $"{_version.Major}.{_version.Minor}.{Math.Max(0, _version.Build)}";

    // ── what's remembered between runs ──

    public sealed class Saved
    {
        public string Install { get; set; } = "";
        public List<SavedTicket> Tickets { get; set; } = [];
    }

    public sealed class SavedTicket
    {
        public int Number { get; set; }
        public string Link { get; set; } = "";
        public string Subject { get; set; } = "";
        public DateTime Utc { get; set; }
    }

    private static string SavedFile => Path.Combine(DataDir, "feedback.json");

    public static Saved Load()
    {
        try
        {
            if (File.Exists(SavedFile) && JsonSerializer.Deserialize(File.ReadAllText(SavedFile), pxdFeedbackCoreJson.Default.Saved) is { } s) return s;
        }
        catch { /* damaged: start again */ }
        return new Saved();
    }

    private static void Save(Saved s)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(SavedFile, JsonSerializer.Serialize(s, pxdFeedbackCoreJson.Indented.Saved));
        }
        catch { /* not being able to remember a ticket mustn't lose it */ }
    }

    /// <summary>A random id for this install (made once): lets the developer see two tickets came from the same place.</summary>
    public static string InstallId()
    {
        var s = Load();
        if (s.Install.Length == 0)
        {
            s.Install = Guid.NewGuid().ToString("N")[..16];
            Save(s);
        }
        return s.Install;
    }

    // ── facts about this copy ──

    /// <summary>"Windows 11 (10.0.26100) x64".</summary>
    public static string OsName()
    {
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        if (OperatingSystem.IsWindows())
        {
            var v = Environment.OSVersion.Version;
            return $"Windows {(v.Build >= 22000 ? "11" : "10")} ({v.Major}.{v.Minor}.{v.Build}) {arch}";
        }
        return $"{RuntimeInformation.OSDescription} {arch}";
    }

    /// <summary>The standard block every ticket's diagnostics start with, then the app's own text.</summary>
    public static string Diagnostics(string app, Func<string>? extra)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"App: {app} {AppVersion()}");
        sb.AppendLine($"OS: {OsName()}");
        sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Started: {DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime:d\\.hh\\:mm} ago");
        if (extra is not null)
        {
            sb.AppendLine();
            try { sb.AppendLine(extra()); }
            catch (Exception ex) { sb.AppendLine($"(the app's own diagnostics failed: {ex.Message})"); }
        }
        return sb.ToString();
    }

    private static readonly Regex Secret = new("key|token|secret|password|passwd|pwd|auth|cookie|credential", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether a setting's name looks like it holds a key, token or password.</summary>
    public static bool IsSecret(string name) => Secret.IsMatch(name);

    /// <summary>Settings JSON with every value whose key looks like a key, token or password replaced by "(hidden)".</summary>
    public static string Redacted(string json)
    {
        string text;
        try
        {
            var node = JsonNode.Parse(json);
            Hide(node);
            text = node?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "";
        }
        catch { text = "(not readable as JSON, left out)"; }
        return text.Length > 6000 ? text[..6000] + "\n…" : text;
    }

    private static void Hide(JsonNode? n)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                {
                    if (IsSecret(key) && o[key] is JsonValue) o[key] = "(hidden)";
                    else Hide(o[key]);
                }
                break;
            case JsonArray a:
                foreach (var item in a) Hide(item);
                break;
        }
    }

    // ── sending ──

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    internal sealed record Answer([property: JsonPropertyName("number")] int Number, [property: JsonPropertyName("link")] string? Link, [property: JsonPropertyName("error")] string? Error);

    internal sealed record Body(
        [property: JsonPropertyName("app")] string App, [property: JsonPropertyName("appVersion")] string AppVersion,
        [property: JsonPropertyName("os")] string Os, [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("subject")] string Subject, [property: JsonPropertyName("message")] string Message,
        [property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("diagnostics")] string Diagnostics, [property: JsonPropertyName("install")] string Install);

    /// <summary>Makes the request from what the person filled in (kind is an index into Kinds).</summary>
    public static Request Make(string app, int kind, string subject, string message, string name, string email, bool includeDiagnostics, Func<string>? extra) =>
        new(app, AppVersion(), OsName(), Kinds[Math.Clamp(kind, 0, Kinds.Length - 1)].Key, subject.Trim(), message.Trim(), name.Trim(), email.Trim(),
            includeDiagnostics ? Diagnostics(app, extra) : "", InstallId());

    /// <summary>Opens the ticket. Throws InvalidOperationException with a reason to show the person when it doesn't go.</summary>
    public static async Task<Sent> SendAsync(Request r, CancellationToken ct = default)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(
                new Body(r.App, r.AppVersion, r.Os, r.Kind, r.Subject, r.Message, r.Name, r.Email, r.Diagnostics, r.Install),
                pxdFeedbackCoreJson.Default.Body),
        };
        // X-Pax: the site's guard for every change; X-Pxd-App: from an app, not the web form.
        msg.Headers.Add("X-Pax", "1");
        msg.Headers.Add("X-Pxd-App", "1");
        msg.Headers.UserAgent.ParseAdd($"pxdFeedback/1 ({r.App.Replace(' ', '-')}/{r.AppVersion})");
        HttpResponseMessage res;
        try { res = await Http.SendAsync(msg, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException("Couldn't reach pxd support. Check your internet connection and try again.");
        }
        using (res)
        {
            Answer? a = null;
            try { a = await res.Content.ReadFromJsonAsync(pxdFeedbackCoreJson.Default.Answer, ct).ConfigureAwait(false); } catch { /* not JSON */ }
            if (!res.IsSuccessStatusCode || a is null || a.Number <= 0)
                throw new InvalidOperationException(a?.Error ?? $"pxd support didn't take it ({(int)res.StatusCode}). Try again in a little while.");
            var link = a.Link ?? "";
            var saved = Load();
            saved.Tickets.Insert(0, new SavedTicket { Number = a.Number, Link = link, Subject = r.Subject.Length > 0 ? r.Subject : FirstLine(r.Message), Utc = DateTime.UtcNow });
            if (saved.Tickets.Count > 30) saved.Tickets.RemoveRange(30, saved.Tickets.Count - 30);
            Save(saved);
            return new Sent(a.Number, link);
        }
    }

    private static string FirstLine(string s)
    {
        var line = s.Split('\n')[0].Trim();
        return line.Length > 80 ? line[..80] + "…" : line;
    }

    public const string ThanksTitle = "Thanks, it's sent";

    /// <summary>The line under the ticket number once it's open (the link goes under it).</summary>
    public static string ThanksText(bool emailed) => emailed
        ? "You'll get an email when there's an answer. You can also read and add to your ticket on its page:"
        : "Answers appear on your ticket's page. Keep the link; this app remembers it too.";

    /// <summary>Opens a ticket's page in the browser (only https/http links).</summary>
    public static void OpenLink(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch { /* no browser: the link is on screen to copy */ }
    }

    // ── self-test ──

    /// <summary>
    /// Sends a ticket to a stand-in desk on 127.0.0.1 (never the real one) and checks the headers, that the body has the
    /// app's name and version, that ticket #1001 was remembered and that a password-like setting is hidden.
    /// Uses <paramref name="dir"/> as the data folder for the test.
    /// </summary>
    public static (bool Ok, string Detail) SelfTest(string app, string dir)
    {
        var keepDir = DataDir;
        var keepUrl = Environment.GetEnvironmentVariable("PXD_FEEDBACK_URL");
        var desk = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            DataDir = dir;
            Directory.CreateDirectory(dir);
            try { File.Delete(SavedFile); } catch { }
            desk.Start();
            var port = ((IPEndPoint)desk.LocalEndpoint).Port;
            Environment.SetEnvironmentVariable("PXD_FEEDBACK_URL", $"http://127.0.0.1:{port}/api/support/tickets");
            var served = Task.Run(() => Serve(desk));
            var req = Make(app, 0, "Self-test", "A self-test ticket.", "", "", true, () => Redacted("{\"Theme\":\"dark\",\"ApiToken\":\"abc123\"}"));
            var sent = SendAsync(req).GetAwaiter().GetResult();
            var (headers, body) = served.GetAwaiter().GetResult();
            var hidden = req.Diagnostics.Contains("(hidden)") && !req.Diagnostics.Contains("abc123");
            var ok = sent.Number == 1001 && headers == "1/1" && body.Contains($"\"app\":\"{app}\"") && body.Contains(AppVersion())
                     && Load().Tickets.Any(t => t.Number == 1001) && hidden;
            return (ok, $"ticket #{sent.Number} sent to a stand-in desk, OS reads \"{req.Os}\"" + (ok ? "" : $"; headers {headers}, hidden {hidden}, body {body[..Math.Min(200, body.Length)]}"));
        }
        catch (Exception ex) { return (false, ex.Message); }
        finally
        {
            try { desk.Stop(); } catch { }
            Environment.SetEnvironmentVariable("PXD_FEEDBACK_URL", keepUrl);
            DataDir = keepDir;
        }
    }

    // One request: reads the headers and the body (Content-Length or chunked), answers like the real desk.
    private static (string Headers, string Body) Serve(TcpListener desk)
    {
        using var client = desk.AcceptTcpClient();
        using var s = client.GetStream();
        var buf = new List<byte>();
        int Next() { var b = s.ReadByte(); if (b < 0) throw new EndOfStreamException(); return b; }
        string ReadLine()
        {
            var line = new List<byte>();
            while (true)
            {
                var b = Next();
                if (b == '\n') break;
                if (b != '\r') line.Add((byte)b);
            }
            return Encoding.ASCII.GetString(line.ToArray());
        }
        var head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ReadLine();
        for (var line = ReadLine(); line.Length > 0; line = ReadLine())
        {
            var i = line.IndexOf(':');
            if (i > 0) head[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        if (head.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            while (true)
            {
                var size = Convert.ToInt32(ReadLine().Split(';')[0].Trim(), 16);
                if (size == 0) { ReadLine(); break; }
                for (var i = 0; i < size; i++) buf.Add((byte)Next());
                ReadLine();
            }
        }
        else if (head.TryGetValue("Content-Length", out var cl))
        {
            for (var i = 0; i < int.Parse(cl); i++) buf.Add((byte)Next());
        }
        var answer = Encoding.UTF8.GetBytes("{\"number\":1001,\"key\":\"k\",\"link\":\"https://pxdtek.com/support/t/1001-k\"}");
        var reply = Encoding.ASCII.GetBytes($"HTTP/1.1 201 Created\r\nContent-Type: application/json\r\nContent-Length: {answer.Length}\r\nConnection: close\r\n\r\n");
        s.Write(reply);
        s.Write(answer);
        string Header(string k) => head.TryGetValue(k, out var v) ? v : "";
        return ($"{Header("X-Pax")}/{Header("X-Pxd-App")}", Encoding.UTF8.GetString(buf.ToArray()));
    }
}

/// <summary>pxdFeedbackCore's JSON, generated at build time so it works without reflection (trimming, native AOT).</summary>
[JsonSerializable(typeof(pxdFeedbackCore.Saved))]
[JsonSerializable(typeof(pxdFeedbackCore.Answer))]
[JsonSerializable(typeof(pxdFeedbackCore.Body))]
internal sealed partial class pxdFeedbackCoreJson : JsonSerializerContext
{
    private static pxdFeedbackCoreJson? _indented;
    public static pxdFeedbackCoreJson Indented => _indented ??= new pxdFeedbackCoreJson(new JsonSerializerOptions { WriteIndented = true });
}

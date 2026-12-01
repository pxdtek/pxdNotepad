using System.Net.Http;
using System.Text.Json;

namespace pxdStandard;

/// <summary>
/// "Is there a newer version?" while the app is open (the one at start is UpdateAtStart), told apart from "couldn't
/// ask", for an About page. Finding and installing the download is pxdUpdate's.
/// </summary>
public static class UpdateCheck
{
    public enum Answer { Current, Newer, NoAnswer }

    public sealed record Result(Answer Answer, Version? Latest = null, string? Zip = null, string? Sum = null);

    public static async Task<Result> AskAsync(string repo, string assetPattern, Version current)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("pxd-update/1.0");
        foreach (var api in pxdUpdate.ApiBases())
        {
            try
            {
                using var doc = JsonDocument.Parse(await http.GetStringAsync($"{api}/repos/{repo}/releases/latest").ConfigureAwait(false));
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("tag_name", out var tag)
                    || pxdUpdate.ParseVersion(tag.GetString()) is not { } latest) continue;
                if (latest <= current) return new Result(Answer.Current, latest);
                return await pxdUpdate.FindUpdateAsync(repo, assetPattern, current).ConfigureAwait(false) is { } plan
                    ? new Result(Answer.Newer, latest, plan.Zip, plan.Sum)
                    : new Result(Answer.NoAnswer);
            }
            catch
            {
                /* blocked, offline, or a filter's block page: the next one */
            }
        }
        return new Result(Answer.NoAnswer);
    }
}

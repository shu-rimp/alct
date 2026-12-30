using AlctClient.Utils;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace AlctClient.Core;

internal sealed record UpdateInfo(string LatestVersion, string DownloadUrl, string ReleaseNotes);

internal static class UpdateChecker
{
    private static readonly HttpClient _http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }) { Timeout = TimeSpan.FromSeconds(10) };

    internal static async Task<UpdateInfo?> CheckAsync(string serverUrl = BuildConstants.SERVER_URL, Version? current = null)
    {
        try
        {
            var url = serverUrl.TrimEnd('/') + "/update/version.json";
            using var response = await _http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                Logger.Info("UpdateCheck", $"Failed: HTTP {(int)response.StatusCode}");
                return null;
            }

            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var root = doc.RootElement;
            if (!root.TryGetProperty("latest_version", out var v) ||
                !root.TryGetProperty("download_url",   out var u) ||
                !root.TryGetProperty("release_notes",  out _)) return null;

            var latestVersion = v.GetString();
            var downloadUrl   = u.GetString();
            if (string.IsNullOrEmpty(latestVersion) || string.IsNullOrEmpty(downloadUrl)) return null;

            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var parsed)
                || parsed.Scheme != Uri.UriSchemeHttps) return null;

            current ??= Assembly.GetExecutingAssembly().GetName().Version;
            bool newer = IsNewer(latestVersion, current);
            Logger.Info("UpdateCheck", $"current={current?.ToString(3)}, published={latestVersion}, newer={newer}");
            if (!newer) return null;
            return new UpdateInfo(latestVersion, downloadUrl, SelectNotes(root, L.Locale));
        }
        catch (Exception ex)
        {
            Logger.Info("UpdateCheck", $"Failed: {ex.GetType().Name}");
            return null;
        }
    }

    // release_notes는 한국어이고 이미 배포된 버전도 읽는 필드라 그대로 둔다. 다른 언어는 release_notes_i18n에 따로 담겨 온다.
    internal static string SelectNotes(JsonElement root, string locale)
    {
        if (locale != "ko" && root.TryGetProperty("release_notes_i18n", out var byLocale) && byLocale.ValueKind == JsonValueKind.Object)
            foreach (var candidate in new[] { locale, L.DEFAULT_LOCALE })
                if (byLocale.TryGetProperty(candidate, out var notes) && notes.GetString() is { Length: > 0 } text) return text;
        return root.GetProperty("release_notes").GetString() ?? string.Empty;
    }

    private static bool IsNewer(string serverVersion, Version? asm)
    {
        if (!Version.TryParse(serverVersion, out var server)) return false;
        if (asm is null) return false;
        var current = new Version(asm.Major, asm.Minor, Math.Max(asm.Build, 0));
        var latest  = new Version(server.Major, server.Minor, Math.Max(server.Build, 0));
        return latest > current;
    }
}

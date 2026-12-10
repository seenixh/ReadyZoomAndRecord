using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ReadyZoom;

/// <summary>The newest release on GitHub.</summary>
internal sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public required string PageUrl { get; init; }
    public string Notes { get; init; } = "";
    public string? ExeUrl { get; set; }
    public long ExeSize { get; set; }
    public string? Sha256 { get; set; }
    public string VersionText => Updates.Text(Version);
}

/// <summary>
/// Checking GitHub for a newer Ready Zoom and Record, downloading it, and swapping it in. The release's
/// ReadyZoomAndRecord.exe replaces the running one (Windows allows renaming a running program, not overwriting it),
/// so this works for installed and stand-alone copies alike, without an administrator.
/// </summary>
internal static class Updates
{
    public const string ProjectUrl = "https://github.com/seenixh/ReadyZoomAndRecord";
    public const string ReleasesUrl = ProjectUrl + "/releases";
    public const string IssuesUrl = ProjectUrl + "/issues";
    const string LatestApi = "https://api.github.com/repos/seenixh/ReadyZoomAndRecord/releases/latest";
    public const string ExeName = "ReadyZoomAndRecord.exe";
    public const string ProductName = "Ready Zoom and Record";

    /// <summary>
    /// Test aids: pretend to be another version / ask another address. Set by the test harness, or in Debug builds by the
    /// READYZOOM_TEST_VERSION and READYZOOM_TEST_API environment variables (with READYZOOM_TEST_QUICK=1 for short waits),
    /// for trying updates in the running app.
    /// </summary>
    internal static string? FakeVersion = DebugEnv("READYZOOM_TEST_VERSION"), ApiOverride = DebugEnv("READYZOOM_TEST_API");
    internal static readonly bool Quick = DebugEnv("READYZOOM_TEST_QUICK") == "1";

    static string? DebugEnv(string name)
    {
#if DEBUG
        return Environment.GetEnvironmentVariable(name);
#else
        return null;
#endif
    }

    static readonly HttpClient http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ReadyZoomAndRecord/" + Text(Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0))));
        return c;
    }

    public static Version Current =>
        FakeVersion != null && Version.TryParse(FakeVersion, out var v) ? Normalize(v)
            : Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0));

    public static string CurrentText => Text(Current);
    public static string Text(Version v) => v.ToString(3);
    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>"v1.2.0", "1.2" or "Ready Zoom and Record 1.2" → 1.2.0; null if there's no version in it.</summary>
    public static Version? Parse(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        int start = 0;
        while (start < tag.Length && !char.IsDigit(tag[start])) start++;
        int end = start;
        while (end < tag.Length && (char.IsDigit(tag[end]) || tag[end] == '.')) end++;
        string s = tag[start..end].Trim('.');
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out var v) ? Normalize(v) : null;
    }

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    /// <summary>Asks GitHub for the newest release. Throws with a readable message when it can't.</summary>
    public static async Task<UpdateInfo> LatestAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, ApiOverride ?? LatestApi);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        HttpResponseMessage resp;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            resp = await http.SendAsync(req, timeout.Token);
        }
        catch (HttpRequestException ex) { throw new Exception("GitHub couldn't be reached. Check your internet connection.", ex); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new Exception("GitHub didn't answer in time. Try again later."); }
        using (resp)
        {
            if (resp.StatusCode == HttpStatusCode.NotFound) throw new Exception("No releases were found on GitHub yet.");
            if ((int)resp.StatusCode is 403 or 429) throw new Exception("GitHub is limiting how often this network can check. Try again in an hour.");
            if (!resp.IsSuccessStatusCode) throw new Exception($"GitHub answered with an error ({(int)resp.StatusCode} {resp.ReasonPhrase}).");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            string? tag = Str(root, "tag_name");
            var v = Parse(tag) ?? throw new Exception($"The newest release's version (\"{tag}\") couldn't be read.");
            var info = new UpdateInfo { Version = v, PageUrl = Str(root, "html_url") ?? ReleasesUrl + "/latest", Notes = Str(root, "body") ?? "" };
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    if (!string.Equals(Str(a, "name"), ExeName, StringComparison.OrdinalIgnoreCase)) continue;
                    info.ExeUrl = Str(a, "browser_download_url");
                    info.ExeSize = a.TryGetProperty("size", out var size) && size.TryGetInt64(out long n) ? n : 0;
                    string? digest = Str(a, "digest");
                    if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) info.Sha256 = digest[7..];
                }
            return info;
        }
    }

    /// <summary>Downloads the release's program and checks it. Returns the file's path.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<double>? progress, CancellationToken ct)
    {
        if (u.ExeUrl == null) throw new Exception("This release has no " + ExeName + " to update with. Use the release page instead.");
        string dir = Path.Combine(Path.GetTempPath(), ProductName, "update");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, $"ReadyZoomAndRecord-{u.VersionText}.exe");
        try
        {
            using var resp = await http.GetAsync(u.ExeUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) throw new Exception($"The download failed ({(int)resp.StatusCode} {resp.ReasonPhrase}).");
            long total = resp.Content.Headers.ContentLength ?? u.ExeSize;
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(file))
            {
                var buffer = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            Verify(file, u);
            return file;
        }
        catch (HttpRequestException ex) { TryDelete(file); throw new Exception("GitHub couldn't be reached. Check your internet connection.", ex); }
        catch { TryDelete(file); throw; }
    }

    /// <summary>Only a complete, untampered, newer Ready Zoom and Record gets swapped in.</summary>
    public static void Verify(string file, UpdateInfo u)
    {
        if (u.ExeSize > 0 && new FileInfo(file).Length != u.ExeSize) throw new Exception("The download is incomplete. Try again.");
        if (u.Sha256 != null)
        {
            using var fs = File.OpenRead(file);
            string hash = Convert.ToHexString(SHA256.HashData(fs));
            if (!hash.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase)) throw new Exception("The download doesn't match GitHub's checksum, so it wasn't used.");
        }
        var fvi = FileVersionInfo.GetVersionInfo(file);
        if (!string.Equals(fvi.ProductName, ProductName, StringComparison.Ordinal)) throw new Exception("The downloaded file isn't " + ProductName + ".");
        var v = new Version(fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart);
        if (v <= Current) throw new Exception($"The downloaded file is version {Text(v)}, which isn't newer than this one ({CurrentText}).");
    }

    /// <summary>The copy an update replaced (removed the next time the app starts).</summary>
    public static string OldCopyOf(string exe) => exe + ".old";

    /// <summary>Puts <paramref name="downloaded"/> in place of <paramref name="target"/>. Null on success, otherwise what went wrong (with everything put back).</summary>
    public static string? Install(string downloaded, string target)
    {
        string old = OldCopyOf(target);
        try
        {
            if (File.Exists(old)) { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); }
            File.Move(target, old);
        }
        catch (Exception ex)
        {
            return $"The update couldn't be installed, because {Path.GetFileName(target)} can't be replaced in its folder ({ex.Message}). " +
                   "The release page has an installer instead.";
        }
        try { File.Copy(downloaded, target); }
        catch (Exception ex)
        {
            try { File.Move(old, target); } catch { }
            return "The update couldn't be installed (" + ex.Message + ").";
        }
        try { File.SetAttributes(old, FileAttributes.Hidden); } catch { }
        TryDelete(downloaded);
        return null;
    }

    /// <summary>Undoes <see cref="Install"/> (the new copy couldn't be started).</summary>
    public static void Restore(string target)
    {
        string old = OldCopyOf(target);
        try
        {
            if (!File.Exists(old)) return;
            if (File.Exists(target)) File.Delete(target);
            File.Move(old, target);
            File.SetAttributes(target, FileAttributes.Normal);
        }
        catch { }
    }

    /// <summary>Removes the copy an update replaced. False while it's still in use (the old copy is closing).</summary>
    public static bool CleanUp(string target)
    {
        string old = OldCopyOf(target);
        if (!File.Exists(old)) return true;
        try
        {
            File.SetAttributes(old, FileAttributes.Normal);
            File.Delete(old);
            return true;
        }
        catch { return false; }
    }

    static void TryDelete(string file) { try { File.Delete(file); } catch { } }
}

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using IpDash.Core.Localization;

namespace IpDash.Core.Update;

/// <summary>A published IpDash release with the files the updater needs.</summary>
public sealed record ReleaseInfo(string Tag, string Version, Uri ExeUrl, Uri SumsUrl, string PageUrl, bool Prerelease);

/// <summary>
/// Finds the newest release on GitHub and downloads its IpDash.exe, refusing anything that does not check out:
/// only HTTPS to github.com / githubusercontent.com, size limits, the SHA-256 listed in the release's SHA256SUMS.txt,
/// and a build-provenance attestation for that exact file in this repository (made by its release workflow).
/// Only contacts GitHub when the user asks.
/// </summary>
public static partial class Updater
{
    public const string Owner = "piogaretto";
    public const string Repo = "ipdash";
    public const string ExeName = "IpDash.exe";
    public const string SumsName = "SHA256SUMS.txt";

    private const string Api = "https://api.github.com/repos/" + Owner + "/" + Repo;
    private const long MaxExeBytes = 300_000_000;
    private const long MaxJsonBytes = 2_000_000;
    private const long MaxSumsBytes = 64_000;

    /// <summary>An HTTP client set up for GitHub (identifies the app, no cookies, few redirects).</summary>
    public static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler { MaxAutomaticRedirections = 5, UseCookies = false };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("IpDash-updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    public static async Task<ReleaseInfo?> GetLatestAsync(HttpClient http, CancellationToken ct = default)
    {
        var json = await GetTextAsync(http, new Uri(Api + "/releases?per_page=30"), MaxJsonBytes, ct) ?? "[]";
        return PickLatest(json);
    }

    /// <summary>The newest non-draft release (by version) that has both IpDash.exe and SHA256SUMS.txt.</summary>
    internal static ReleaseInfo? PickLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        ReleaseInfo? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!tag.StartsWith('v') || !TryParseVersion(tag[1..], out _)) continue;
            Uri? exe = null, sums = null;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsTrustedHost(uri)) continue;
                    if (name == ExeName) exe = uri;
                    else if (name == SumsName) sums = uri;
                }
            if (exe is null || sums is null) continue;
            var page = r.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            var pre = r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
            var info = new ReleaseInfo(tag, tag[1..], exe, sums, page, pre);
            if (best is null || CompareVersions(info.Version, best.Version) > 0) best = info;
        }
        return best;
    }

    /// <summary>
    /// Downloads the release's IpDash.exe to <paramref name="destination"/> and verifies it. Returns its SHA-256.
    /// Deletes the file and throws if any check fails.
    /// </summary>
    public static async Task<string> DownloadVerifiedAsync(HttpClient http, ReleaseInfo release, string destination,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var sums = await GetTextAsync(http, release.SumsUrl, MaxSumsBytes, ct) ?? "";
        var expected = ExpectedHash(sums, ExeName)
            ?? throw new InvalidDataException(L.T("La release no publica el SHA-256 de {0}.", ExeName));

        try
        {
            var actual = await DownloadToFileAsync(http, release.ExeUrl, destination, MaxExeBytes, progress, ct);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("El archivo descargado no coincide con su SHA-256 publicado. No se instaló nada."));
            if (!await HasAttestationAsync(http, actual, ct))
                throw new InvalidDataException(L.T("GitHub no tiene una atestación de procedencia para este archivo. No se instaló nada."));
            return actual;
        }
        catch
        {
            TryDelete(destination);
            throw;
        }
    }

    /// <summary>SHA-256 of a file, lower-case hex.</summary>
    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>True when GitHub holds a build-provenance attestation for this digest in this repository.</summary>
    private static async Task<bool> HasAttestationAsync(HttpClient http, string sha256, CancellationToken ct)
    {
        var json = await GetTextAsync(http, new Uri($"{Api}/attestations/sha256:{sha256}"), MaxJsonBytes, ct, allowNotFound: true);
        if (json is null) return false;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("attestations", out var list)
            && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0;
    }

    /// <summary>The hash for a file name in a "hash  name" checksum list.</summary>
    internal static string? ExpectedHash(string sums, string fileName)
    {
        foreach (var raw in sums.Split('\n'))
        {
            var m = SumLine().Match(raw.Trim());
            if (m.Success && m.Groups[2].Value == fileName) return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    [GeneratedRegex(@"^([0-9a-fA-F]{64})\s+\*?(\S+)$")]
    private static partial Regex SumLine();

    /// <summary>Only HTTPS on the default port to GitHub and its download hosts.</summary>
    internal static bool IsTrustedHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
         || uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
         || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static async Task<string?> GetTextAsync(HttpClient http, Uri url, long max, CancellationToken ct, bool allowNotFound = false)
    {
        using var response = await SendAsync(http, url, ct);
        if (allowNotFound && response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        await CopyLimitedAsync(stream, buffer, max, response.Content.Headers.ContentLength, null, ct);
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static async Task<string> DownloadToFileAsync(HttpClient http, Uri url, string destination, long max,
        IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await SendAsync(http, url, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        await using (var file = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
            await CopyLimitedAsync(stream, file, max, response.Content.Headers.ContentLength, progress, ct);
        // Hash what is on disk, which is what will run.
        return HashFile(destination);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, Uri url, CancellationToken ct)
    {
        if (!IsTrustedHost(url)) throw new InvalidDataException(L.T("Dirección de descarga no permitida: {0}", url.Host));
        var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        // Redirects must also stay on GitHub over HTTPS.
        if (response.RequestMessage?.RequestUri is not { } final || !IsTrustedHost(final))
        {
            response.Dispose();
            throw new InvalidDataException(L.T("La descarga fue redirigida fuera de GitHub."));
        }
        return response;
    }

    private static async Task CopyLimitedAsync(Stream from, Stream to, long max, long? length, IProgress<double>? progress, CancellationToken ct)
    {
        if (length > max) throw new InvalidDataException(L.T("El archivo es demasiado grande."));
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await from.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > max) throw new InvalidDataException(L.T("El archivo es demasiado grande."));
            await to.WriteAsync(buffer.AsMemory(0, read), ct);
            if (length > 0) progress?.Report((double)total / length.Value);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- Versions: 1.2.3 or 1.2.3-beta.1 (SemVer precedence) ----

    public static bool TryParseVersion(string text, out (int Major, int Minor, int Patch, string[] Pre) version)
    {
        version = default;
        var m = VersionPattern().Match(text);
        if (!m.Success) return false;
        if (!int.TryParse(m.Groups[1].Value, out var a) || !int.TryParse(m.Groups[2].Value, out var b) || !int.TryParse(m.Groups[3].Value, out var c))
            return false;
        version = (a, b, c, m.Groups[4].Success ? m.Groups[4].Value.Split('.') : []);
        return true;
    }

    [GeneratedRegex(@"^(\d{1,6})\.(\d{1,6})\.(\d{1,6})(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$")]
    private static partial Regex VersionPattern();

    /// <summary>Negative when a is older than b. Unparseable versions count as oldest.</summary>
    public static int CompareVersions(string a, string b)
    {
        var okA = TryParseVersion(a, out var x);
        var okB = TryParseVersion(b, out var y);
        if (!okA || !okB) return okA.CompareTo(okB);
        var c = x.Major.CompareTo(y.Major);
        if (c == 0) c = x.Minor.CompareTo(y.Minor);
        if (c == 0) c = x.Patch.CompareTo(y.Patch);
        if (c != 0) return c;
        // A release is newer than any of its pre-releases.
        if (x.Pre.Length == 0 && y.Pre.Length == 0) return 0;
        if (x.Pre.Length == 0) return 1;
        if (y.Pre.Length == 0) return -1;
        for (var i = 0; i < Math.Min(x.Pre.Length, y.Pre.Length); i++)
        {
            var nx = int.TryParse(x.Pre[i], out var ix);
            var ny = int.TryParse(y.Pre[i], out var iy);
            c = nx && ny ? ix.CompareTo(iy) : nx ? -1 : ny ? 1 : string.CompareOrdinal(x.Pre[i], y.Pre[i]);
            if (c != 0) return Math.Sign(c);
        }
        return x.Pre.Length.CompareTo(y.Pre.Length);
    }
}

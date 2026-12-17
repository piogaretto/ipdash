using IpDash.Core.Localization;
using System.Text;

namespace IpDash.Core.Scan;

/// <summary>
/// MAC prefix → manufacturer, from the IEEE public registry (oui.csv). The file is downloaded only when the
/// user asks for it and is cached locally.
/// </summary>
public sealed class OuiDatabase
{
    public const string SourceUrl = "https://standards-oui.ieee.org/oui/oui.csv";
    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);

    public string CachePath { get; }
    public bool IsLoaded => _vendors.Count > 0;
    public int Count => _vendors.Count;

    public OuiDatabase(string cachePath)
    {
        CachePath = cachePath;
        if (File.Exists(cachePath) && new FileInfo(cachePath).Length <= MaxBytes)
        {
            try { Load(File.ReadAllText(cachePath)); } catch (IOException) { }
        }
    }

    public string Lookup(string mac)
    {
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length < 6) return "";
        if (_vendors.TryGetValue(hex[..6], out var v)) return v;
        // Locally administered addresses (random MACs on phones, VMs) have no vendor.
        var first = Convert.ToByte(hex[..2], 16);
        return (first & 0x02) != 0 ? L.T("(MAC aleatoria / local)") : "";
    }

    private const long MaxBytes = 30_000_000;

    public async Task DownloadAsync(HttpClient http, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(SourceUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        // Redirects may only stay on the IEEE site and on HTTPS.
        var final = response.RequestMessage?.RequestUri;
        if (final is null || !IsTrustedSource(final)) throw new InvalidDataException(L.T("La lista no vino del sitio del IEEE."));
        if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException(L.T("La lista es demasiado grande."));
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var limited = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (limited.Length + read > MaxBytes) throw new InvalidDataException(L.T("La lista es demasiado grande."));
            limited.Write(buffer, 0, read);
        }
        var csv = Encoding.UTF8.GetString(limited.ToArray());
        var before = _vendors.Count;
        Load(csv);
        if (_vendors.Count == before && before == 0) throw new InvalidDataException(L.T("La lista descargada no tiene el formato esperado."));
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, csv, Encoding.UTF8, ct);
    }

    internal static bool IsTrustedSource(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        (uri.Host.Equals("ieee.org", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".ieee.org", StringComparison.OrdinalIgnoreCase));

    /// <summary>Parses IEEE oui.csv: Registry,Assignment,Organization Name,Organization Address.</summary>
    internal void Load(string csv)
    {
        foreach (var line in csv.Split('\n'))
        {
            var fields = SplitCsv(line);
            if (fields.Count < 3 || fields[1].Length != 6 || !fields[1].All(Uri.IsHexDigit)) continue;
            _vendors[fields[1]] = Net.TextSafety.Printable(fields[2], 120);
        }
    }

    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else if (c != '\r') sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }
}

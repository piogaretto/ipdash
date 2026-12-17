using System.Net;
using System.Net.Sockets;
using IpDash.Core.Localization;

namespace IpDash.Core.Diagnostics;

public static class HostInput
{
    /// <summary>Accepts an IPv4/IPv6 address or a DNS name (letters, digits, '-', '.'; up to 253 chars).</summary>
    public static bool IsValid(string? host, out string error)
    {
        error = "";
        host = host?.Trim() ?? "";
        if (host.Length == 0) { error = L.T("Escribí una IP o un nombre (ej. 8.8.8.8 o google.com)."); return false; }
        if (IPAddress.TryParse(host, out var ip) && (ip.AddressFamily == AddressFamily.InterNetworkV6 || Net.IpUtil.TryParse(host, out _)))
            return true;
        // Digits and dots only must be a proper IPv4 address (no octal-looking "010.1.1.1").
        if (host.All(c => char.IsAsciiDigit(c) || c == '.'))
        {
            error = L.T("'{0}' no es una IP ni un nombre válido.", Net.TextSafety.Printable(host, 60));
            return false;
        }
        if (host.Length > 253 || host.StartsWith('.') || host.StartsWith('-') || host.Contains("..")
            || host.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.')))
        {
            error = L.T("'{0}' no es una IP ni un nombre válido.", Net.TextSafety.Printable(host, 60));
            return false;
        }
        return true;
    }

    /// <summary>Resolves a host to one address, preferring IPv4.</summary>
    public static async Task<IPAddress> ResolveAsync(string host, CancellationToken ct)
    {
        host = host.Trim();
        if (IPAddress.TryParse(host, out var ip)) return ip;
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? addresses.FirstOrDefault()
            ?? throw new InvalidOperationException(L.T("No se pudo resolver {0}.", host));
    }

    /// <summary>Parses "22,80,443,8000-8010". At most <paramref name="max"/> ports.</summary>
    public static bool TryParsePorts(string? text, out List<int> ports, out string error, int max = 1024)
    {
        ports = [];
        error = "";
        foreach (var raw in (text ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim();
            int a, b;
            if (part.Contains('-'))
            {
                var ends = part.Split('-', 2);
                if (!int.TryParse(ends[0], out a) || !int.TryParse(ends[1], out b)) { error = L.T("Puerto inválido: {0}", part); return false; }
            }
            else if (int.TryParse(part, out a)) b = a;
            else { error = L.T("Puerto inválido: {0}", Net.TextSafety.Printable(part, 20)); return false; }

            if (a is < 1 or > 65535 || b is < 1 or > 65535 || b < a) { error = L.T("Los puertos van de 1 a 65535: {0}", part); return false; }
            for (var p = a; p <= b; p++)
            {
                if (!ports.Contains(p)) ports.Add(p);
                if (ports.Count > max) { error = L.T("Demasiados puertos (máximo {0}).", max); return false; }
            }
        }
        if (ports.Count == 0) { error = L.T("Indicá al menos un puerto (ej. 80,443)."); return false; }
        ports.Sort();
        return true;
    }
}

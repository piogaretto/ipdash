using IpDash.Core.Localization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using IpDash.Core.Dhcp;
using IpDash.Core.Net;

namespace IpDash.Core.Scan;

public sealed class ScanOptions
{
    public int PingTimeoutMs { get; init; } = 800;
    public int MaxParallel { get; init; } = 64;
    public bool ResolveNames { get; init; } = true;
    public bool ScanPorts { get; init; }
    public IReadOnlyList<int> Ports { get; init; } = [22, 80, 443, 445, 3389, 8080, 9100];
    public HashSet<string> LocalAddresses { get; init; } = [];
    public HashSet<string> Gateways { get; init; } = [];

    /// <summary>
    /// Subnets directly attached to this PC (address + mask). ARP is only used inside them: for other
    /// addresses Windows would answer with the gateway's MAC and every address would look alive.
    /// </summary>
    public List<(IPAddress Address, IPAddress Mask)> LocalSubnets { get; init; } = [];

    internal bool IsOnLink(IPAddress ip) => LocalSubnets.Any(s => IpUtil.SameSubnet(ip, s.Address, s.Mask));
}

/// <summary>Finds live hosts in an IPv4 range with ping and ARP, then adds name, MAC, vendor and open ports.</summary>
public sealed class NetworkScanner(OuiDatabase? oui = null)
{
    public const int MaxHosts = 4096;

    /// <summary>Parses "192.168.1.0/24", "192.168.1.10-192.168.1.50" or "192.168.1.10-50".</summary>
    public static bool TryParseRange(string text, out uint first, out uint last, out string error)
    {
        first = last = 0;
        error = "";
        text = text.Trim();
        if (text.Contains('/'))
        {
            var parts = text.Split('/');
            if (!IpUtil.TryParse(parts[0], out var ip) || !int.TryParse(parts[1], out var prefix) || prefix is < 8 or > 32)
            { error = L.T("Formato: 192.168.1.0/24"); return false; }
            var mask = IpUtil.ToUInt32(IpUtil.MaskFromPrefix(prefix));
            var net = IpUtil.ToUInt32(ip) & mask;
            var bcast = net | ~mask;
            (first, last) = prefix >= 31 ? (net, bcast) : (net + 1, bcast - 1);
        }
        else if (text.Contains('-'))
        {
            var parts = text.Split('-', 2, StringSplitOptions.TrimEntries);
            if (!IpUtil.TryParse(parts[0], out var a)) { error = L.T("La IP inicial no es válida."); return false; }
            first = IpUtil.ToUInt32(a);
            if (IpUtil.TryParse(parts[1], out var b)) last = IpUtil.ToUInt32(b);
            else if (byte.TryParse(parts[1], out var octet)) last = (first & 0xFFFFFF00) | octet;
            else { error = L.T("La IP final no es válida."); return false; }
        }
        else if (IpUtil.TryParse(text, out var single))
        {
            first = last = IpUtil.ToUInt32(single);
        }
        else
        {
            error = L.T("Escribí un rango: 192.168.1.0/24 o 192.168.1.1-254");
            return false;
        }

        if (last < first) { error = L.T("El final del rango es menor que el inicio."); return false; }
        if (last - first + 1 > MaxHosts) { error = L.T("El rango es muy grande (máximo {0} direcciones).", MaxHosts); return false; }
        return true;
    }

    /// <summary>The adapter's own subnet as a scan range, capped to /20.</summary>
    public static string SuggestRange(string ip, string mask)
    {
        if (!IpUtil.TryParse(ip, out var a) || !IpUtil.TryParse(mask, out var m) || !IpUtil.IsValidMask(m)) return "192.168.1.0/24";
        var prefix = Math.Max(IpUtil.PrefixLength(m), 20);
        return $"{IpUtil.Network(a, IpUtil.MaskFromPrefix(prefix))}/{prefix}";
    }

    /// <param name="found">Called (from worker threads) for each live host as soon as it is found and once more when enriched.</param>
    /// <param name="progress">Number of addresses checked so far.</param>
    public async Task ScanAsync(uint first, uint last, ScanOptions options, Action<ScanResult> found,
        IProgress<int>? progress = null, CancellationToken ct = default)
    {
        using var gate = new SemaphoreSlim(options.MaxParallel);
        var done = 0;
        var tasks = new List<Task>();
        for (var v = first; v <= last && v >= first; v++)
        {
            await gate.WaitAsync(ct);
            var value = v;
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    await ProbeAsync(value, options, found, ct);
                }
                catch (OperationCanceledException) { }
                finally
                {
                    gate.Release();
                    progress?.Report(Interlocked.Increment(ref done));
                }
            }, CancellationToken.None));
            if (v == uint.MaxValue) break;
        }
        await Task.WhenAll(tasks);
        ct.ThrowIfCancellationRequested();
    }

    private async Task<ScanResult?> ProbeAsync(uint value, ScanOptions options, Action<ScanResult> found, CancellationToken ct)
    {
        var ip = IpUtil.ToAddress(value);
        var ipText = ip.ToString();

        var pingTask = PingAsync(ip, options.PingTimeoutMs, ct);
#pragma warning disable CA1416 // Guarded by OperatingSystem.IsWindows().
        var arpTask = OperatingSystem.IsWindows() && options.IsOnLink(ip) ? Task.Run(() => ArpNative.Resolve(ip), ct) : Task.FromResult<byte[]?>(null);
#pragma warning restore CA1416
        var latency = await pingTask;
        var mac = await arpTask;
        var isLocal = options.LocalAddresses.Contains(ipText);
        if (latency is null && mac is null && !isLocal) return null;

        var result = new ScanResult
        {
            Ip = ipText,
            SortKey = value,
            LatencyMs = latency,
            IsThisComputer = isLocal,
            IsGateway = options.Gateways.Contains(ipText),
        };
        if (mac is not null)
        {
            result.Mac = DhcpPacket.FormatMac(mac);
            result.Vendor = oui?.Lookup(result.Mac) ?? "";
        }
        found(result);

        var enrich = new List<Task>();
        if (options.ResolveNames) enrich.Add(ResolveNameAsync(result, ip, ct));
        if (options.ScanPorts) enrich.Add(ScanPortsAsync(result, ip, options.Ports, ct));
        if (enrich.Count > 0)
        {
            await Task.WhenAll(enrich);
            found(result);
        }
        return result;
    }

    private static async Task<long?> PingAsync(IPAddress ip, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, TimeSpan.FromMilliseconds(timeoutMs), cancellationToken: ct);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (PingException)
        {
            return null;
        }
    }

    private static async Task ResolveNameAsync(ScanResult result, IPAddress ip, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var entry = await Dns.GetHostEntryAsync(ip.ToString(), timeout.Token);
            if (!string.IsNullOrEmpty(entry.HostName) && entry.HostName != ip.ToString())
                result.HostName = Net.TextSafety.HostName(entry.HostName, 253);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
        {
        }
    }

    private static async Task ScanPortsAsync(ScanResult result, IPAddress ip, IReadOnlyList<int> ports, CancellationToken ct)
    {
        var open = await Task.WhenAll(ports.Select(async port =>
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(400);
            try
            {
                await client.ConnectAsync(ip, port, timeout.Token);
                return port;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                return -1;
            }
        }));
        lock (result.OpenPorts)
            result.OpenPorts.AddRange(open.Where(p => p > 0).Order());
    }
}

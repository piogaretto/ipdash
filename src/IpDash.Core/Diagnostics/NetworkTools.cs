using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using IpDash.Core.Localization;

namespace IpDash.Core.Diagnostics;

public enum PortState { Open, Closed, Filtered }

public sealed record PortResult(int Port, PortState State, long Ms);

/// <summary>Ping, traceroute and TCP port test. Output is reported line by line through <c>write</c>.</summary>
public static class NetworkTools
{
    public static async Task PingAsync(string host, int count, Action<string> write, CancellationToken ct)
    {
        count = Math.Clamp(count, 1, 1000);
        var ip = await HostInput.ResolveAsync(host, ct);
        write(L.T("Haciendo ping a {0} [{1}] {2} veces:", host.Trim(), ip, count));
        using var ping = new Ping();
        var times = new List<long>();
        var buffer = new byte[32];
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var started = Stopwatch.GetTimestamp();
            try
            {
                var reply = await ping.SendPingAsync(ip, TimeSpan.FromSeconds(2), buffer, new PingOptions(128, false), ct);
                if (reply.Status == IPStatus.Success)
                {
                    times.Add(reply.RoundtripTime);
                    write(L.T("Respuesta de {0}: tiempo={1} ms TTL={2}", reply.Address, reply.RoundtripTime, reply.Options?.Ttl.ToString() ?? "?"));
                }
                else write(L.T("Sin respuesta ({0}).", StatusText(reply.Status)));
            }
            catch (PingException ex)
            {
                write(L.T("Error: {0}", ex.InnerException?.Message ?? ex.Message));
            }
            if (i < count - 1)
            {
                var wait = TimeSpan.FromSeconds(1) - Stopwatch.GetElapsedTime(started);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            }
        }
        var lost = count - times.Count;
        write("");
        write(L.T("Enviados {0}, recibidos {1}, perdidos {2} ({3:0}% de pérdida).", count, times.Count, lost, 100.0 * lost / count));
        if (times.Count > 0)
            write(L.T("Tiempo mínimo {0} ms, máximo {1} ms, promedio {2:0} ms.", times.Min(), times.Max(), times.Average()));
    }

    public static async Task TracerouteAsync(string host, int maxHops, bool resolveNames, Action<string> write, CancellationToken ct)
    {
        maxHops = Math.Clamp(maxHops, 1, 64);
        var target = await HostInput.ResolveAsync(host, ct);
        write(L.T("Ruta hacia {0} [{1}], máximo {2} saltos:", host.Trim(), target, maxHops));
        using var ping = new Ping();
        var buffer = new byte[32];
        for (var ttl = 1; ttl <= maxHops; ttl++)
        {
            ct.ThrowIfCancellationRequested();
            IPAddress? hop = null;
            var times = new List<string>();
            for (var probe = 0; probe < 3; probe++)
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    var reply = await ping.SendPingAsync(target, TimeSpan.FromSeconds(1.5), buffer, new PingOptions(ttl, true), ct);
                    if (reply.Status is IPStatus.Success or IPStatus.TtlExpired)
                    {
                        hop ??= reply.Address;
                        // TtlExpired replies report RoundtripTime 0, so measure it here.
                        times.Add($"{Math.Max(reply.RoundtripTime, sw.ElapsedMilliseconds),4} ms");
                    }
                    else times.Add("   *   ");
                }
                catch (PingException)
                {
                    times.Add("   *   ");
                }
            }

            var name = "";
            if (hop is not null && resolveNames)
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(1.5));
                    var entry = await Dns.GetHostEntryAsync(hop.ToString(), timeout.Token);
                    if (entry.HostName != hop.ToString()) name = Net.TextSafety.HostName(entry.HostName, 253) + " ";
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
            }

            var where = hop is null ? L.T("Tiempo de espera agotado.") : $"{name}[{hop}]";
            write($"{ttl,3}  {string.Join("  ", times)}  {where}");
            if (hop is not null && hop.Equals(target))
            {
                write(L.T("Traza completa."));
                return;
            }
        }
        write(L.T("Se alcanzó el máximo de saltos sin llegar al destino."));
    }

    public static async Task<List<PortResult>> TestPortsAsync(string host, IReadOnlyList<int> ports, int timeoutMs,
        Action<string> write, CancellationToken ct)
    {
        var ip = await HostInput.ResolveAsync(host, ct);
        write(L.T("Probando {0} puertos TCP en {1} [{2}]…", ports.Count, host.Trim(), ip));
        var results = new List<PortResult>();
        using var gate = new SemaphoreSlim(32);
        var tasks = ports.Select(async port =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var r = await TestPortAsync(ip, port, timeoutMs, ct);
                lock (results) results.Add(r);
            }
            finally { gate.Release(); }
        });
        await Task.WhenAll(tasks);
        results.Sort((a, b) => a.Port.CompareTo(b.Port));
        foreach (var r in results.Where(r => r.State == PortState.Open))
            write(L.T("  {0,-14} abierto ({1} ms)", Scan.ScanResult.PortName(r.Port), r.Ms));
        var closed = results.Count(r => r.State == PortState.Closed);
        var filtered = results.Count(r => r.State == PortState.Filtered);
        write("");
        write(L.T("{0} abiertos, {1} cerrados (rechazan la conexión), {2} sin respuesta (filtrados por un firewall o equipo apagado).",
            results.Count(r => r.State == PortState.Open), closed, filtered));
        return results;
    }

    private static async Task<PortResult> TestPortAsync(IPAddress ip, int port, int timeoutMs, CancellationToken ct)
    {
        using var client = new TcpClient(ip.AddressFamily);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(ip, port, timeout.Token);
            return new PortResult(port, PortState.Open, sw.ElapsedMilliseconds);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return new PortResult(port, PortState.Closed, sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return new PortResult(port, PortState.Filtered, sw.ElapsedMilliseconds);
        }
    }

    private static string StatusText(IPStatus status) => status switch
    {
        IPStatus.TimedOut => L.T("tiempo de espera agotado"),
        IPStatus.DestinationHostUnreachable => L.T("host inaccesible"),
        IPStatus.DestinationNetworkUnreachable => L.T("red inaccesible"),
        IPStatus.TtlExpired => L.T("TTL expirado en tránsito"),
        _ => status.ToString(),
    };
}

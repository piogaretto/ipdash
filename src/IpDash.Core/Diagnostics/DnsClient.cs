using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using IpDash.Core.Localization;
using IpDash.Core.Net;

namespace IpDash.Core.Diagnostics;

public enum DnsType : ushort { A = 1, NS = 2, CNAME = 5, SOA = 6, PTR = 12, MX = 15, TXT = 16, AAAA = 28 }

public sealed record DnsRecord(string Name, string Type, uint Ttl, string Data);

public sealed record DnsAnswer(IPAddress Server, int ResponseCode, long Ms, IReadOnlyList<DnsRecord> Records)
{
    public string ResponseText => ResponseCode switch
    {
        0 => "NOERROR",
        2 => L.T("SERVFAIL (el servidor falló)"),
        3 => L.T("NXDOMAIN (el nombre no existe)"),
        5 => L.T("REFUSED (el servidor rechazó la consulta)"),
        _ => $"RCODE {ResponseCode}",
    };
}

/// <summary>
/// Small DNS client (RFC 1035) to query a specific server. Responses are untrusted input: every read is
/// bounds-checked, compression pointers can only point backwards and are limited in number.
/// </summary>
public static class DnsClient
{
    private const int MaxMessage = 65535;

    /// <summary>The first IPv4 DNS server configured on a connected adapter.</summary>
    public static IPAddress? SystemDnsServer() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => { try { return n.GetIPProperties().DnsAddresses; } catch (NetworkInformationException) { return []; } })
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    public static async Task<DnsAnswer> QueryAsync(string name, DnsType type, IPAddress server, CancellationToken ct)
    {
        name = name.Trim().TrimEnd('.');
        if (type == DnsType.PTR && IPAddress.TryParse(name, out var ip)) name = ReverseName(ip);

        var id = (ushort)Random.Shared.Next(ushort.MaxValue + 1);
        var query = BuildQuery(id, name, type);
        var sw = Stopwatch.StartNew();

        byte[] response;
        using (var udp = new UdpClient(server.AddressFamily))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                await udp.SendAsync(query, new IPEndPoint(server, 53), timeout.Token);
                while (true)
                {
                    var result = await udp.ReceiveAsync(timeout.Token);
                    // Ignore datagrams that are not the answer to this query (spoofing / stray packets).
                    if (result.RemoteEndPoint.Address.Equals(server) && result.Buffer.Length >= 12
                        && BinaryPrimitives.ReadUInt16BigEndian(result.Buffer) == id)
                    {
                        response = result.Buffer;
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException(L.T("El servidor DNS {0} no respondió.", server));
            }
        }

        // Truncated: repeat over TCP.
        if ((response[2] & 0x02) != 0) response = await QueryTcpAsync(query, server, ct);

        var (rcode, records) = Parse(response, id);
        return new DnsAnswer(server, rcode, sw.ElapsedMilliseconds, records);
    }

    private static async Task<byte[]> QueryTcpAsync(byte[] query, IPAddress server, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var tcp = new TcpClient(server.AddressFamily);
        await tcp.ConnectAsync(server, 53, timeout.Token);
        var stream = tcp.GetStream();
        var prefixed = new byte[query.Length + 2];
        BinaryPrimitives.WriteUInt16BigEndian(prefixed, (ushort)query.Length);
        query.CopyTo(prefixed, 2);
        await stream.WriteAsync(prefixed, timeout.Token);
        var lenBuf = new byte[2];
        await stream.ReadExactlyAsync(lenBuf, timeout.Token);
        var len = BinaryPrimitives.ReadUInt16BigEndian(lenBuf);
        var data = new byte[len];
        await stream.ReadExactlyAsync(data, timeout.Token);
        return data;
    }

    internal static byte[] BuildQuery(ushort id, string name, DnsType type)
    {
        var buf = new List<byte>(64);
        buf.AddRange([(byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0]); // RD, 1 question
        if (name.Length > 253) throw new ArgumentException(L.T("El nombre es demasiado largo."));
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length > 63 || label.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
                throw new ArgumentException(L.T("'{0}' no es un nombre DNS válido.", TextSafety.Printable(name, 60)));
            buf.Add((byte)bytes.Length);
            buf.AddRange(bytes);
        }
        buf.Add(0);
        buf.AddRange([(byte)((ushort)type >> 8), (byte)type, 0, 1]); // class IN
        return buf.ToArray();
    }

    internal static (int ResponseCode, List<DnsRecord> Records) Parse(byte[] msg, ushort expectedId)
    {
        if (msg.Length < 12 || msg.Length > MaxMessage) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
        if (BinaryPrimitives.ReadUInt16BigEndian(msg) != expectedId) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
        if ((msg[2] & 0x80) == 0) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
        var rcode = msg[3] & 0x0F;
        int qd = BinaryPrimitives.ReadUInt16BigEndian(msg.AsSpan(4));
        int an = BinaryPrimitives.ReadUInt16BigEndian(msg.AsSpan(6));
        int ns = BinaryPrimitives.ReadUInt16BigEndian(msg.AsSpan(8));

        var pos = 12;
        for (var i = 0; i < qd; i++)
        {
            ReadName(msg, ref pos);
            Need(msg, pos, 4);
            pos += 4;
        }

        var records = new List<DnsRecord>();
        // Answers, then authority records (they carry the SOA when the name does not exist).
        for (var i = 0; i < an + ns && records.Count < 500; i++)
        {
            var owner = ReadName(msg, ref pos);
            Need(msg, pos, 10);
            var type = BinaryPrimitives.ReadUInt16BigEndian(msg.AsSpan(pos));
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(msg.AsSpan(pos + 4));
            int rdlen = BinaryPrimitives.ReadUInt16BigEndian(msg.AsSpan(pos + 8));
            pos += 10;
            Need(msg, pos, rdlen);
            var rdStart = pos;
            pos += rdlen;
            records.Add(new DnsRecord(owner, TypeName(type), ttl, DecodeData(msg, type, rdStart, rdlen)));
        }
        return (rcode, records);
    }

    private static string DecodeData(byte[] msg, ushort type, int start, int len)
    {
        var p = start;
        switch ((DnsType)type)
        {
            case DnsType.A when len == 4:
                return new IPAddress(msg.AsSpan(start, 4)).ToString();
            case DnsType.AAAA when len == 16:
                return new IPAddress(msg.AsSpan(start, 16)).ToString();
            case DnsType.CNAME or DnsType.NS or DnsType.PTR:
                return ReadName(msg, ref p);
            case DnsType.MX when len >= 3:
                var pref = BinaryPrimitives.ReadUInt16BigEndian(msg.AsSpan(start));
                p += 2;
                return $"{pref} {ReadName(msg, ref p)}";
            case DnsType.TXT:
                var parts = new List<string>();
                var end = start + len;
                while (p < end)
                {
                    int n = msg[p++];
                    if (p + n > end) break;
                    parts.Add(TextSafety.Printable(Encoding.UTF8.GetString(msg, p, n), 255));
                    p += n;
                }
                return string.Join(" ", parts.Select(s => $"\"{s}\""));
            case DnsType.SOA:
                var mname = ReadName(msg, ref p);
                var rname = ReadName(msg, ref p);
                Need(msg, p, 20);
                return $"{mname} {rname} serial {BinaryPrimitives.ReadUInt32BigEndian(msg.AsSpan(p))}";
            default:
                return Convert.ToHexString(msg, start, Math.Min(len, 64)) + (len > 64 ? "…" : "");
        }
    }

    /// <summary>Reads a possibly compressed name. Pointers must go backwards and are limited, so loops are impossible.</summary>
    internal static string ReadName(byte[] msg, ref int pos)
    {
        var labels = new List<string>();
        var cursor = pos;
        var jumped = false;
        var jumps = 0;
        var total = 0;
        while (true)
        {
            Need(msg, cursor, 1);
            int len = msg[cursor];
            if (len == 0) { cursor++; break; }
            if ((len & 0xC0) == 0xC0)
            {
                Need(msg, cursor, 2);
                var target = ((len & 0x3F) << 8) | msg[cursor + 1];
                if (target >= cursor || ++jumps > 32) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
                if (!jumped) { pos = cursor + 2; jumped = true; }
                cursor = target;
                continue;
            }
            if ((len & 0xC0) != 0 || len > 63) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
            Need(msg, cursor + 1, len);
            total += len + 1;
            if (total > 255) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
            labels.Add(TextSafety.HostName(Encoding.ASCII.GetString(msg, cursor + 1, len), 63));
            cursor += len + 1;
        }
        if (!jumped) pos = cursor;
        return labels.Count == 0 ? "." : string.Join('.', labels);
    }

    private static void Need(byte[] msg, int pos, int count)
    {
        if (pos < 0 || count < 0 || pos + count > msg.Length) throw new InvalidDataException(L.T("Respuesta DNS inválida."));
    }

    private static string TypeName(ushort t) => Enum.IsDefined(typeof(DnsType), t) ? ((DnsType)t).ToString() : $"TYPE{t}";

    public static string ReverseName(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return string.Join('.', Enumerable.Reverse(bytes)) + ".in-addr.arpa";
        var nibbles = Enumerable.Reverse(Convert.ToHexString(bytes).ToLowerInvariant());
        return string.Join('.', nibbles) + ".ip6.arpa";
    }
}

using System.Net;
using System.Text;
using IpDash.Core.Net;

namespace IpDash.Core.Dhcp;

/// <summary>A BOOTP/DHCP message (RFC 2131) with parse and serialize support.</summary>
public sealed class DhcpPacket
{
    public const int BootRequest = 1;
    public const int BootReply = 2;
    private const int FixedLength = 236;
    private static readonly byte[] MagicCookie = [99, 130, 83, 99];

    public byte Op { get; set; } = BootReply;
    public byte HType { get; set; } = 1; // Ethernet
    public byte HLen { get; set; } = 6;
    public byte Hops { get; set; }
    public uint Xid { get; set; }
    public ushort Secs { get; set; }
    public ushort Flags { get; set; }
    public IPAddress CiAddr { get; set; } = IPAddress.Any;
    public IPAddress YiAddr { get; set; } = IPAddress.Any;
    public IPAddress SiAddr { get; set; } = IPAddress.Any;
    public IPAddress GiAddr { get; set; } = IPAddress.Any;
    public byte[] ChAddr { get; set; } = new byte[16];
    public string ServerName { get; set; } = "";
    public string BootFile { get; set; } = "";

    /// <summary>Options in insertion order. Pad and End are not stored.</summary>
    public List<KeyValuePair<byte, byte[]>> Options { get; } = [];

    public bool BroadcastFlag => (Flags & 0x8000) != 0;

    public string ClientMac => FormatMac(ChAddr.AsSpan(0, Math.Min((int)HLen, 16)));

    public DhcpMessageType? MessageType
    {
        get
        {
            var v = GetOption(DhcpOptionCode.MessageType);
            return v is { Length: 1 } ? (DhcpMessageType)v[0] : null;
        }
        set
        {
            RemoveOption(DhcpOptionCode.MessageType);
            if (value is { } t) Options.Insert(0, new((byte)DhcpOptionCode.MessageType, [(byte)t]));
        }
    }

    public byte[]? GetOption(DhcpOptionCode code)
    {
        foreach (var kv in Options)
            if (kv.Key == (byte)code) return kv.Value;
        return null;
    }

    public IPAddress? GetAddressOption(DhcpOptionCode code)
    {
        var v = GetOption(code);
        return v is { Length: 4 } ? new IPAddress(v) : null;
    }

    public string? GetStringOption(DhcpOptionCode code)
    {
        var v = GetOption(code);
        return v is null ? null : Encoding.ASCII.GetString(v).TrimEnd('\0');
    }

    public void SetOption(DhcpOptionCode code, byte[] value)
    {
        RemoveOption(code);
        Options.Add(new((byte)code, value));
    }

    public void SetOption(DhcpOptionCode code, IPAddress address) => SetOption(code, address.GetAddressBytes());

    public void SetOption(DhcpOptionCode code, IEnumerable<IPAddress> addresses) =>
        SetOption(code, addresses.SelectMany(a => a.GetAddressBytes()).ToArray());

    public void SetOption(DhcpOptionCode code, uint value)
    {
        var b = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b, value);
        SetOption(code, b);
    }

    public void SetOption(DhcpOptionCode code, string value) => SetOption(code, Encoding.ASCII.GetBytes(value));

    public void RemoveOption(DhcpOptionCode code) => Options.RemoveAll(kv => kv.Key == (byte)code);

    public static bool TryParse(ReadOnlySpan<byte> data, out DhcpPacket packet)
    {
        packet = new DhcpPacket();
        if (data.Length < FixedLength + 4) return false;
        if (!data.Slice(FixedLength, 4).SequenceEqual(MagicCookie)) return false;

        packet.Op = data[0];
        packet.HType = data[1];
        packet.HLen = data[2];
        packet.Hops = data[3];
        packet.Xid = ReadU32(data[4..]);
        packet.Secs = (ushort)((data[8] << 8) | data[9]);
        packet.Flags = (ushort)((data[10] << 8) | data[11]);
        packet.CiAddr = new IPAddress(data.Slice(12, 4));
        packet.YiAddr = new IPAddress(data.Slice(16, 4));
        packet.SiAddr = new IPAddress(data.Slice(20, 4));
        packet.GiAddr = new IPAddress(data.Slice(24, 4));
        packet.ChAddr = data.Slice(28, 16).ToArray();
        packet.ServerName = ReadCString(data.Slice(44, 64));
        packet.BootFile = ReadCString(data.Slice(108, 128));
        if (packet.HLen > 16) return false;

        var i = FixedLength + 4;
        while (i < data.Length)
        {
            var code = data[i++];
            if (code == (byte)DhcpOptionCode.Pad) continue;
            if (code == (byte)DhcpOptionCode.End) break;
            if (i >= data.Length) return false;
            var len = data[i++];
            if (i + len > data.Length) return false;
            var value = data.Slice(i, len).ToArray();
            i += len;
            // RFC 3396: repeated options are concatenated.
            var idx = packet.Options.FindIndex(kv => kv.Key == code);
            if (idx >= 0)
                packet.Options[idx] = new(code, [.. packet.Options[idx].Value, .. value]);
            else
                packet.Options.Add(new(code, value));
        }

        return packet.MessageType is not null || packet.Op == BootRequest;
    }

    public byte[] ToBytes()
    {
        var buffer = new List<byte>(548);
        buffer.Add(Op);
        buffer.Add(HType);
        buffer.Add(HLen);
        buffer.Add(Hops);
        buffer.AddRange([(byte)(Xid >> 24), (byte)(Xid >> 16), (byte)(Xid >> 8), (byte)Xid]);
        buffer.AddRange([(byte)(Secs >> 8), (byte)Secs]);
        buffer.AddRange([(byte)(Flags >> 8), (byte)Flags]);
        buffer.AddRange(CiAddr.GetAddressBytes());
        buffer.AddRange(YiAddr.GetAddressBytes());
        buffer.AddRange(SiAddr.GetAddressBytes());
        buffer.AddRange(GiAddr.GetAddressBytes());
        var ch = new byte[16];
        Array.Copy(ChAddr, ch, Math.Min(ChAddr.Length, 16));
        buffer.AddRange(ch);
        buffer.AddRange(FixedString(ServerName, 64));
        buffer.AddRange(FixedString(BootFile, 128));
        buffer.AddRange(MagicCookie);

        foreach (var (code, value) in Options)
        {
            // Values longer than 255 bytes are split into several instances (RFC 3396).
            var offset = 0;
            do
            {
                var chunk = Math.Min(255, value.Length - offset);
                buffer.Add(code);
                buffer.Add((byte)chunk);
                buffer.AddRange(value.AsSpan(offset, chunk).ToArray());
                offset += chunk;
            } while (offset < value.Length);
        }
        buffer.Add((byte)DhcpOptionCode.End);

        // Some clients drop replies shorter than the minimum BOOTP size.
        while (buffer.Count < 300) buffer.Add(0);
        return buffer.ToArray();
    }

    public static string FormatMac(ReadOnlySpan<byte> mac) => Convert.ToHexString(mac).Chunk(2)
        .Select(c => new string(c)).Aggregate((a, b) => a + ":" + b);

    /// <summary>Normalizes "aa-bb-cc-dd-ee-ff", "AABB.CCDD.EEFF", etc. to "AA:BB:CC:DD:EE:FF".</summary>
    public static bool TryNormalizeMac(string? text, out string mac)
    {
        mac = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var hex = new string(text.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12 || text.Count(c => !Uri.IsHexDigit(c) && c is not (':' or '-' or '.' or ' ')) > 0)
            return false;
        mac = FormatMac(Convert.FromHexString(hex));
        return true;
    }

    private static uint ReadU32(ReadOnlySpan<byte> s) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(s);

    private static string ReadCString(ReadOnlySpan<byte> s)
    {
        var end = s.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? s : s[..end]);
    }

    private static byte[] FixedString(string s, int length)
    {
        var b = new byte[length];
        var src = Encoding.ASCII.GetBytes(s);
        Array.Copy(src, b, Math.Min(src.Length, length - 1));
        return b;
    }

    public override string ToString() =>
        $"{MessageType?.ToString() ?? "BOOTP"} xid=0x{Xid:x8} mac={ClientMac} ciaddr={CiAddr} yiaddr={YiAddr}";
}

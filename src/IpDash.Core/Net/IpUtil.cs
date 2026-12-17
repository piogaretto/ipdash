using IpDash.Core.Localization;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace IpDash.Core.Net;

/// <summary>Helpers for IPv4 addresses expressed as host-order 32-bit integers.</summary>
public static class IpUtil
{
    public static uint ToUInt32(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException(L.T("Solo se admiten direcciones IPv4."), nameof(address));
        Span<byte> bytes = stackalloc byte[4];
        address.TryWriteBytes(bytes, out _);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    public static IPAddress ToAddress(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return new IPAddress(bytes);
    }

    /// <summary>
    /// Strict dotted-decimal IPv4 parser: exactly four decimal octets 0-255, no leading zeros, no hex/octal,
    /// no scope ids or extra characters. Values that pass can be handed to netsh without further escaping.
    /// </summary>
    public static bool TryParse(string? text, out IPAddress address)
    {
        address = IPAddress.None;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        if (trimmed.Length > 15) return false;

        var octets = new byte[4];
        var count = 0;
        foreach (var part in trimmed.Split('.'))
        {
            if (count == 4 || part.Length is 0 or > 3) return false;
            if (part.Length > 1 && part[0] == '0') return false;
            var value = 0;
            foreach (var c in part)
            {
                if (c is < '0' or > '9') return false;
                value = value * 10 + (c - '0');
            }
            if (value > 255) return false;
            octets[count++] = (byte)value;
        }
        if (count != 4) return false;
        address = new IPAddress(octets);
        return true;
    }

    public static IPAddress Parse(string text) =>
        TryParse(text, out var a) ? a : throw new FormatException(L.T("'{0}' no es una dirección IPv4 válida.", text));

    /// <summary>A valid mask is a run of 1 bits followed by 0 bits (e.g. 255.255.255.0).</summary>
    public static bool IsValidMask(IPAddress mask)
    {
        var m = ToUInt32(mask);
        var inverted = ~m;
        return (inverted & (inverted + 1)) == 0;
    }

    public static int PrefixLength(IPAddress mask) => System.Numerics.BitOperations.PopCount(ToUInt32(mask));

    public static IPAddress MaskFromPrefix(int prefix)
    {
        if (prefix is < 0 or > 32) throw new ArgumentOutOfRangeException(nameof(prefix));
        return ToAddress(prefix == 0 ? 0u : uint.MaxValue << (32 - prefix));
    }

    public static IPAddress Network(IPAddress ip, IPAddress mask) => ToAddress(ToUInt32(ip) & ToUInt32(mask));

    public static IPAddress Broadcast(IPAddress ip, IPAddress mask) => ToAddress((ToUInt32(ip) & ToUInt32(mask)) | ~ToUInt32(mask));

    public static bool SameSubnet(IPAddress a, IPAddress b, IPAddress mask) =>
        (ToUInt32(a) & ToUInt32(mask)) == (ToUInt32(b) & ToUInt32(mask));
}

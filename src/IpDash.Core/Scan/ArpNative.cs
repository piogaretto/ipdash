using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IpDash.Core.Scan;

[SupportedOSPlatform("windows")]
internal static partial class ArpNative
{
    [LibraryImport("iphlpapi.dll")]
    private static partial int SendARP(uint destIp, uint srcIp, [Out] byte[] macAddr, ref uint physAddrLen);

    /// <summary>Resolves the MAC of a host on the local subnet. Finds hosts that ignore ping. Blocks up to ~1–3 s.</summary>
    public static byte[]? Resolve(IPAddress ip)
    {
        var mac = new byte[6];
        uint len = (uint)mac.Length;
        // SendARP wants the address in network byte order as it sits in memory.
        var dest = BinaryPrimitives.ReadUInt32LittleEndian(ip.GetAddressBytes());
        return SendARP(dest, 0, mac, ref len) == 0 && len == 6 ? mac : null;
    }
}

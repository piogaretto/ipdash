using System.Net;
using System.Net.NetworkInformation;

namespace IpDash.Core.Net;

public static class IpConflictDetector
{
    /// <summary>True if some host already answers on <paramref name="ip"/>. Hosts that block ping are not detected.</summary>
    public static async Task<bool> IsInUseAsync(IPAddress ip, CancellationToken ct = default)
    {
        using var ping = new Ping();
        for (var i = 0; i < 2; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(ip, TimeSpan.FromMilliseconds(500), cancellationToken: ct);
                if (reply.Status == IPStatus.Success) return true;
            }
            catch (PingException)
            {
                return false;
            }
        }
        return false;
    }

    /// <summary>The usual gateway for a subnet: the first host address (e.g. 192.168.1.1).</summary>
    public static IPAddress? SuggestGateway(IPAddress ip, IPAddress mask)
    {
        if (!IpUtil.IsValidMask(mask) || IpUtil.PrefixLength(mask) > 30) return null;
        var gw = IpUtil.ToAddress(IpUtil.ToUInt32(IpUtil.Network(ip, mask)) + 1);
        return gw.Equals(ip) ? null : gw;
    }
}

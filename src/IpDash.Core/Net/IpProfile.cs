using System.Net;

namespace IpDash.Core.Net;

/// <summary>An IPv4 configuration that can be applied to an adapter, optionally saved by name.</summary>
public sealed class IpProfile
{
    public string Name { get; set; } = "";
    public bool UseDhcp { get; set; }
    public string Address { get; set; } = "";
    public string SubnetMask { get; set; } = "255.255.255.0";
    public string Gateway { get; set; } = "";
    public List<string> DnsServers { get; set; } = [];

    /// <summary>When UseDhcp is true, obtain DNS from DHCP too; otherwise use <see cref="DnsServers"/>.</summary>
    public bool DnsFromDhcp { get; set; } = true;

    public IpProfile Clone()
    {
        var p = (IpProfile)MemberwiseClone();
        p.DnsServers = [.. DnsServers];
        return p;
    }

    public List<string> Validate()
    {
        var errors = new List<string>();
        foreach (var d in DnsServers.Where(d => !string.IsNullOrWhiteSpace(d)))
            if (!IpUtil.TryParse(d, out _)) errors.Add($"DNS: '{d}' no es una IPv4 válida.");
        if (UseDhcp) return errors;

        var okIp = IpUtil.TryParse(Address, out var ip);
        if (!okIp) errors.Add($"IP: '{Address}' no es una IPv4 válida.");
        var okMask = IpUtil.TryParse(SubnetMask, out var mask) && IpUtil.IsValidMask(mask) && IpUtil.PrefixLength(mask) is > 0 and < 32;
        if (!okMask) errors.Add($"Máscara: '{SubnetMask}' no es válida.");

        if (okIp && okMask)
        {
            if (IpUtil.PrefixLength(mask) < 31 && (ip.Equals(IpUtil.Network(ip, mask)) || ip.Equals(IpUtil.Broadcast(ip, mask))))
                errors.Add("La IP no puede ser la dirección de red ni la de broadcast.");
        }

        if (!string.IsNullOrWhiteSpace(Gateway))
        {
            if (!IpUtil.TryParse(Gateway, out var gw)) errors.Add($"Gateway: '{Gateway}' no es una IPv4 válida.");
            else if (okIp && okMask && !IpUtil.SameSubnet(ip, gw, mask)) errors.Add("El gateway no está en la misma subred que la IP.");
            else if (okIp && gw.Equals(ip)) errors.Add("El gateway no puede ser la misma IP del equipo.");
        }
        return errors;
    }

    public override string ToString() => UseDhcp ? $"{Name} (DHCP)" : $"{Name} ({Address})";
}

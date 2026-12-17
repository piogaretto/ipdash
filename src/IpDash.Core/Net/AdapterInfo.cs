using IpDash.Core.Localization;
using System.Net.NetworkInformation;

namespace IpDash.Core.Net;

public sealed record AdapterAddress(string Address, string SubnetMask)
{
    public override string ToString() => $"{Address}/{IpUtil.PrefixLength(IpUtil.Parse(SubnetMask))}";
}

/// <summary>A snapshot of one network adapter's IPv4 settings.</summary>
public sealed class AdapterInfo
{
    public string Id { get; init; } = "";
    /// <summary>Connection name shown by Windows, e.g. "Ethernet" or "Wi-Fi".</summary>
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public int InterfaceIndex { get; init; }
    public string Mac { get; init; } = "";
    public OperationalStatus Status { get; init; }
    public NetworkInterfaceType Type { get; init; }
    public long SpeedBitsPerSecond { get; init; }
    public bool DhcpEnabled { get; init; }
    public IReadOnlyList<AdapterAddress> Addresses { get; init; } = [];
    public IReadOnlyList<string> Gateways { get; init; } = [];
    public IReadOnlyList<string> DnsServers { get; init; } = [];
    public string DhcpServer { get; init; } = "";

    public bool IsUp => Status == OperationalStatus.Up;
    public string PrimaryAddress => Addresses.FirstOrDefault()?.Address ?? "";
    public string PrimaryMask => Addresses.FirstOrDefault()?.SubnetMask ?? "";
    public string PrimaryGateway => Gateways.FirstOrDefault() ?? "";

    public string StatusText => Status switch
    {
        OperationalStatus.Up => L.T("Conectado"),
        OperationalStatus.Down => L.T("Desconectado"),
        OperationalStatus.NotPresent => L.T("No presente"),
        OperationalStatus.Dormant => L.T("En espera"),
        _ => Status.ToString(),
    };

    public string ModeText => DhcpEnabled ? L.T("DHCP") : L.T("IP fija");

    public string TypeText => Type switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => "Ethernet",
        _ => Type.ToString(),
    };

    /// <summary>The adapter's current settings as an editable profile.</summary>
    public IpProfile ToProfile() => new()
    {
        Name = Name,
        UseDhcp = DhcpEnabled,
        Address = PrimaryAddress,
        SubnetMask = string.IsNullOrEmpty(PrimaryMask) ? "255.255.255.0" : PrimaryMask,
        Gateway = PrimaryGateway,
        DnsServers = [.. DnsServers],
        DnsFromDhcp = DhcpEnabled,
    };
}

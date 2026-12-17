using IpDash.Core.Localization;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;

namespace IpDash.Core.Net;

/// <summary>Reads adapters and changes their IPv4 settings through netsh. Needs administrator rights to apply.</summary>
public static class AdapterService
{
    private static readonly HashSet<NetworkInterfaceType> Skipped =
    [
        NetworkInterfaceType.Loopback,
        NetworkInterfaceType.Tunnel,
        NetworkInterfaceType.Unknown,
    ];

    public static IReadOnlyList<AdapterInfo> GetAdapters()
    {
        var result = new List<AdapterInfo>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (Skipped.Contains(nic.NetworkInterfaceType) || !nic.Supports(NetworkInterfaceComponent.IPv4)) continue;

            IPInterfaceProperties props;
            IPv4InterfaceProperties? v4;
            try
            {
                props = nic.GetIPProperties();
                v4 = props.GetIPv4Properties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }
            if (v4 is null) continue;

            var mac = nic.GetPhysicalAddress().GetAddressBytes();
            result.Add(new AdapterInfo
            {
                Id = nic.Id,
                Name = nic.Name,
                Description = nic.Description,
                InterfaceIndex = v4.Index,
                Mac = mac.Length == 6 ? Dhcp.DhcpPacket.FormatMac(mac) : "",
                Status = nic.OperationalStatus,
                Type = nic.NetworkInterfaceType,
                SpeedBitsPerSecond = nic.OperationalStatus == OperationalStatus.Up ? nic.Speed : 0,
                DhcpEnabled = OperatingSystem.IsWindows() && v4.IsDhcpEnabled,
                Addresses = props.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask is not null)
                    // Skip APIPA (169.254.x.x) when the adapter also has a real address.
                    .OrderBy(a => a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    .Select(a => new AdapterAddress(a.Address.ToString(), a.IPv4Mask.ToString()))
                    .ToList(),
                Gateways = props.GatewayAddresses
                    .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any))
                    .Select(g => g.Address.ToString()).ToList(),
                DnsServers = props.DnsAddresses
                    .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                    .Select(d => d.ToString()).ToList(),
                DhcpServer = OperatingSystem.IsWindows()
                    ? props.DhcpServerAddresses.FirstOrDefault(d => d.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? ""
                    : "",
            });
        }

        return result
            .OrderByDescending(a => a.IsUp)
            .ThenBy(a => a.Type == NetworkInterfaceType.Ethernet ? 0 : 1)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Builds the netsh commands that apply <paramref name="profile"/> to an adapter.</summary>
    public static IReadOnlyList<string[]> BuildNetshCommands(int interfaceIndex, IpProfile profile)
    {
        var name = $"name={interfaceIndex.ToString(CultureInfo.InvariantCulture)}";
        var commands = new List<string[]>();

        if (profile.UseDhcp)
        {
            commands.Add(["interface", "ipv4", "set", "address", name, "source=dhcp"]);
        }
        else
        {
            var gateway = string.IsNullOrWhiteSpace(profile.Gateway) ? "none" : Canonical(profile.Gateway);
            commands.Add(["interface", "ipv4", "set", "address", name, "source=static",
                $"address={Canonical(profile.Address)}", $"mask={Canonical(profile.SubnetMask)}", $"gateway={gateway}"]);
        }

        var dns = profile.DnsServers.Where(d => !string.IsNullOrWhiteSpace(d)).Select(Canonical).Distinct().ToList();
        if (profile.UseDhcp && profile.DnsFromDhcp)
        {
            commands.Add(["interface", "ipv4", "set", "dnsservers", name, "source=dhcp"]);
        }
        else if (dns.Count == 0)
        {
            commands.Add(["interface", "ipv4", "set", "dnsservers", name, "source=static", "address=none", "validate=no"]);
        }
        else
        {
            commands.Add(["interface", "ipv4", "set", "dnsservers", name, "source=static", $"address={dns[0]}", "register=primary", "validate=no"]);
            for (var i = 1; i < dns.Count; i++)
                commands.Add(["interface", "ipv4", "add", "dnsservers", name, $"address={dns[i]}",
                    $"index={(i + 1).ToString(CultureInfo.InvariantCulture)}", "validate=no"]);
        }
        return commands;
    }

    /// <summary>Re-serializes a validated address so only digits and dots ever reach the command line.</summary>
    private static string Canonical(string ip) => IpUtil.Parse(ip).ToString();

    [SupportedOSPlatform("windows")]
    public static async Task ApplyAsync(int interfaceIndex, IpProfile profile, CancellationToken ct = default)
    {
        var errors = profile.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));

        if (interfaceIndex <= 0) throw new ArgumentOutOfRangeException(nameof(interfaceIndex));
        foreach (var command in BuildNetshCommands(interfaceIndex, profile))
        {
            var result = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("netsh.exe"), command, ct);
            // netsh returns 1 with "DHCP is already enabled" when switching an adapter that already uses DHCP.
            if (!result.Success && !(profile.UseDhcp && command.Contains("source=dhcp")))
                throw new InvalidOperationException($"netsh {string.Join(' ', command)}\n{result.Output}");
        }
    }
}

namespace IpDash.Core.Scan;

public sealed class ScanResult
{
    public string Ip { get; init; } = "";
    public uint SortKey { get; init; }
    public string HostName { get; set; } = "";
    public string Mac { get; set; } = "";
    public string Vendor { get; set; } = "";
    /// <summary>Round-trip time in ms, or null when the host did not answer ping (found via ARP).</summary>
    public long? LatencyMs { get; set; }
    public List<int> OpenPorts { get; } = [];
    public bool IsThisComputer { get; set; }
    public bool IsGateway { get; set; }

    public string OpenPortsText => string.Join(", ", OpenPorts.Select(PortName));

    public static string PortName(int port) => port switch
    {
        21 => "21 FTP",
        22 => "22 SSH",
        23 => "23 Telnet",
        53 => "53 DNS",
        80 => "80 HTTP",
        139 => "139 NetBIOS",
        443 => "443 HTTPS",
        445 => "445 SMB",
        554 => "554 RTSP",
        3389 => "3389 RDP",
        5900 => "5900 VNC",
        8080 => "8080 HTTP",
        9100 => "9100 Impresora",
        _ => port.ToString(),
    };
}

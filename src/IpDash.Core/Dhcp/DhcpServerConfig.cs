using System.Net;
using IpDash.Core.Net;

namespace IpDash.Core.Dhcp;

public sealed class DhcpReservation
{
    public string Mac { get; set; } = "";
    public string Ip { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>A single DHCP scope served on one network interface.</summary>
public sealed class DhcpServerConfig
{
    /// <summary>Id of the network adapter to serve on (NetworkInterface.Id).</summary>
    public string InterfaceId { get; set; } = "";

    /// <summary>The adapter's own IPv4 address; used as server identifier and bind address.</summary>
    public string ServerAddress { get; set; } = "192.168.50.1";

    public string PoolStart { get; set; } = "192.168.50.100";
    public string PoolEnd { get; set; } = "192.168.50.200";
    public string SubnetMask { get; set; } = "255.255.255.0";

    /// <summary>Default gateway handed to clients. Empty means none.</summary>
    public string Router { get; set; } = "192.168.50.1";

    public List<string> DnsServers { get; set; } = ["8.8.8.8", "1.1.1.1"];
    public string DomainName { get; set; } = "";
    public int LeaseTimeSeconds { get; set; } = 24 * 3600;

    /// <summary>Ping a candidate address before offering it, to avoid handing out one already in use.</summary>
    public bool PingBeforeOffer { get; set; } = true;

    public List<DhcpReservation> Reservations { get; set; } = [];

    /// <summary>Answer requests forwarded by DHCP relay agents (giaddr set). Off: only the local segment is served.</summary>
    public bool AllowRelayAgents { get; set; }

    public DhcpServerConfig Clone()
    {
        var c = (DhcpServerConfig)MemberwiseClone();
        c.DnsServers = [.. DnsServers];
        c.Reservations = Reservations.Select(r => new DhcpReservation { Mac = r.Mac, Ip = r.Ip, Name = r.Name }).ToList();
        return c;
    }

    /// <summary>Returns human-readable (Spanish) problems; an empty list means the config is usable.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        bool Ip(string value, string label, out IPAddress a)
        {
            if (IpUtil.TryParse(value, out a)) return true;
            errors.Add($"{label}: '{value}' no es una IPv4 válida.");
            return false;
        }

        var okServer = Ip(ServerAddress, "IP del servidor", out var server);
        var okStart = Ip(PoolStart, "Inicio del rango", out var start);
        var okEnd = Ip(PoolEnd, "Fin del rango", out var end);
        var okMask = Ip(SubnetMask, "Máscara", out var mask);
        if (okMask && !IpUtil.IsValidMask(mask)) { errors.Add("La máscara no es válida (ej. 255.255.255.0)."); okMask = false; }

        if (okStart && okEnd && IpUtil.ToUInt32(start) > IpUtil.ToUInt32(end))
            errors.Add("El inicio del rango es mayor que el fin.");

        if (okServer && okMask)
        {
            if (okStart && !IpUtil.SameSubnet(server, start, mask)) errors.Add("El inicio del rango no está en la subred del servidor.");
            if (okEnd && !IpUtil.SameSubnet(server, end, mask)) errors.Add("El fin del rango no está en la subred del servidor.");
            var net = IpUtil.ToUInt32(IpUtil.Network(server, mask));
            var bcast = IpUtil.ToUInt32(IpUtil.Broadcast(server, mask));
            if (okStart && okEnd && (IpUtil.ToUInt32(start) == net || IpUtil.ToUInt32(end) == bcast))
                errors.Add("El rango no puede incluir la dirección de red ni la de broadcast.");
        }

        if (!string.IsNullOrWhiteSpace(Router))
        {
            if (Ip(Router, "Gateway", out var gw) && okServer && okMask && !IpUtil.SameSubnet(server, gw, mask))
                errors.Add("El gateway no está en la subred del servidor.");
        }

        foreach (var dns in DnsServers.Where(d => !string.IsNullOrWhiteSpace(d)))
            Ip(dns, "DNS", out _);

        if (LeaseTimeSeconds < 60) errors.Add("El tiempo de lease debe ser de al menos 60 segundos.");
        if (LeaseTimeSeconds > 365 * 24 * 3600) errors.Add("El tiempo de lease no puede superar un año.");
        if (DomainName.Length > 0 && (DomainName.Length > 253 || Net.TextSafety.HostName(DomainName, 253) != DomainName.Trim()))
            errors.Add("El dominio solo puede tener letras, números, '-' y '.'.");
        if (Reservations.Count > 1024) errors.Add("Demasiadas reservas (máximo 1024).");
        if (DnsServers.Count > 4) errors.Add("Como máximo 4 servidores DNS.");

        var seenMacs = new HashSet<string>();
        var seenIps = new HashSet<string>();
        foreach (var r in Reservations)
        {
            if (!DhcpPacket.TryNormalizeMac(r.Mac, out var mac)) { errors.Add($"Reserva: '{r.Mac}' no es una MAC válida."); continue; }
            if (!seenMacs.Add(mac)) errors.Add($"Reserva: la MAC {mac} está repetida.");
            if (Ip(r.Ip, $"Reserva {mac}", out var rip))
            {
                if (!seenIps.Add(rip.ToString())) errors.Add($"Reserva: la IP {rip} está repetida.");
                if (okServer && okMask && !IpUtil.SameSubnet(server, rip, mask)) errors.Add($"Reserva: {rip} no está en la subred del servidor.");
                if (okServer && rip.Equals(server)) errors.Add($"Reserva: {rip} es la IP del servidor.");
            }
        }

        return errors;
    }
}

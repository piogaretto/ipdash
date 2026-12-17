using IpDash.Core.Localization;
using System.Net;
using IpDash.Core.Net;

namespace IpDash.Core.Dhcp;

/// <summary>A reply to send and where to send it.</summary>
public sealed record DhcpReply(DhcpPacket Packet, IPEndPoint Destination);

/// <summary>
/// The DHCP server's decision logic (RFC 2131), independent of sockets so it can be unit tested.
/// </summary>
public sealed class DhcpEngine
{
    public const int ServerPort = 67;
    public const int ClientPort = 68;
    private static readonly TimeSpan OfferHold = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DeclineHold = TimeSpan.FromMinutes(10);

    private readonly DhcpServerConfig _config;
    private readonly LeaseStore _leases;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<IPAddress, CancellationToken, Task<bool>>? _isInUse;

    private readonly IPAddress _server;
    private readonly IPAddress _mask;
    private readonly uint _poolStart;
    private readonly uint _poolEnd;
    private readonly Dictionary<string, IPAddress> _reservedByMac = new();
    private readonly Dictionary<uint, string> _reservedByIp = new();

    public event Action<string>? Log;

    /// <param name="isInUse">Optional probe (e.g. ping) to detect addresses already used by someone else.</param>
    public DhcpEngine(DhcpServerConfig config, LeaseStore leases, Func<DateTimeOffset>? clock = null,
        Func<IPAddress, CancellationToken, Task<bool>>? isInUse = null)
    {
        var errors = config.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(config));

        _config = config.Clone();
        _leases = leases;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _isInUse = config.PingBeforeOffer ? isInUse : null;
        _server = IpUtil.Parse(config.ServerAddress);
        _mask = IpUtil.Parse(config.SubnetMask);
        _poolStart = IpUtil.ToUInt32(IpUtil.Parse(config.PoolStart));
        _poolEnd = IpUtil.ToUInt32(IpUtil.Parse(config.PoolEnd));

        foreach (var r in config.Reservations)
        {
            DhcpPacket.TryNormalizeMac(r.Mac, out var mac);
            var ip = IpUtil.Parse(r.Ip);
            _reservedByMac[mac] = ip;
            _reservedByIp[IpUtil.ToUInt32(ip)] = mac;
        }
    }

    public IPAddress ServerAddress => _server;

    public async Task<DhcpReply?> HandleAsync(DhcpPacket request, CancellationToken ct = default)
    {
        if (request.Op != DhcpPacket.BootRequest || request.HType != 1 || request.HLen != 6) return null;
        // Relayed packets come from other subnets; only accept them when explicitly enabled.
        if (!request.GiAddr.Equals(IPAddress.Any) && !_config.AllowRelayAgents) return null;
        var mac = request.ClientMac;
        // Broadcast/multicast/all-zero MACs are never real clients.
        if (mac is "00:00:00:00:00:00" or "FF:FF:FF:FF:FF:FF" || (request.ChAddr[0] & 0x01) != 0) return null;

        switch (request.MessageType)
        {
            case DhcpMessageType.Discover: return await HandleDiscoverAsync(request, mac, ct);
            case DhcpMessageType.Request: return HandleRequest(request, mac);
            case DhcpMessageType.Release: HandleRelease(request, mac); return null;
            case DhcpMessageType.Decline: HandleDecline(request, mac); return null;
            case DhcpMessageType.Inform: return HandleInform(request, mac);
            default: return null;
        }
    }

    private async Task<DhcpReply?> HandleDiscoverAsync(DhcpPacket request, string mac, CancellationToken ct)
    {
        var requested = request.GetAddressOption(DhcpOptionCode.RequestedIpAddress);
        var tried = new HashSet<uint>();

        while (true)
        {
            var ip = PickAddress(mac, requested, tried);
            if (ip is null)
            {
                Write(L.T("DISCOVER de {0}: no quedan direcciones libres en el rango.", mac));
                return null;
            }

            // Probe only addresses this client did not already hold.
            var existing = _leases.GetByIp(ip.ToString());
            var known = existing is not null && existing.Mac == mac;
            if (!known && _isInUse is not null && !_reservedByMac.ContainsKey(mac) && await _isInUse(ip, ct))
            {
                Write(L.T("{0} responde a ping aunque no está asignada; se marca como en uso.", ip));
                MarkDeclined(ip, L.T("en uso (ping)"));
                tried.Add(IpUtil.ToUInt32(ip));
                requested = null;
                continue;
            }

            var now = _clock();
            if (existing is null || existing.Mac != mac || existing.State != LeaseState.Bound || existing.Expires <= now)
            {
                _leases.Upsert(new Lease
                {
                    Ip = ip.ToString(),
                    Mac = mac,
                    HostName = ClientHostName(request) ?? existing?.HostName ?? "",
                    State = LeaseState.Offered,
                    Start = now,
                    Expires = now + OfferHold,
                    IsReservation = _reservedByMac.ContainsKey(mac),
                });
            }

            Write(L.T("DISCOVER de {0} → OFFER {1}", mac, ip));
            return BuildReply(request, DhcpMessageType.Offer, ip, includeLease: true);
        }
    }

    private DhcpReply? HandleRequest(DhcpPacket request, string mac)
    {
        var serverId = request.GetAddressOption(DhcpOptionCode.ServerIdentifier);
        var requested = request.GetAddressOption(DhcpOptionCode.RequestedIpAddress);
        IPAddress? ip;

        if (serverId is not null)
        {
            // SELECTING: the client answered an offer, ours or another server's.
            if (!serverId.Equals(_server))
            {
                var offered = _leases.GetByMac(mac);
                if (offered is { State: LeaseState.Offered }) _leases.Remove(offered.Ip);
                Write(L.T("{0} eligió otro servidor DHCP ({1}).", mac, serverId));
                return null;
            }
            ip = requested ?? (request.CiAddr.Equals(IPAddress.Any) ? null : request.CiAddr);
        }
        else if (requested is not null)
        {
            ip = requested; // INIT-REBOOT
        }
        else if (!request.CiAddr.Equals(IPAddress.Any))
        {
            ip = request.CiAddr; // RENEWING / REBINDING
        }
        else
        {
            return null;
        }

        if (ip is null || !IsAllowed(mac, ip))
        {
            Write(L.T("REQUEST de {0} por {1} → NAK", mac, ip?.ToString() ?? "?"));
            return BuildNak(request);
        }

        var now = _clock();
        var lease = TimeSpan.FromSeconds(_config.LeaseTimeSeconds);
        var previous = _leases.GetByIp(ip.ToString());
        _leases.Upsert(new Lease
        {
            Ip = ip.ToString(),
            Mac = mac,
            HostName = ClientHostName(request) ?? previous?.HostName ?? "",
            State = LeaseState.Bound,
            Start = now,
            Expires = now + lease,
            IsReservation = _reservedByMac.ContainsKey(mac),
        });

        Write(L.T("REQUEST de {0} → ACK {1} ({2})", mac, ip, FormatDuration(lease)));
        return BuildReply(request, DhcpMessageType.Ack, ip, includeLease: true);
    }

    private void HandleRelease(DhcpPacket request, string mac)
    {
        var lease = _leases.GetByIp(request.CiAddr.ToString());
        if (lease is null || lease.Mac != mac) return;
        lease.State = LeaseState.Released;
        lease.Expires = _clock();
        _leases.Upsert(lease);
        Write(L.T("RELEASE de {0}: liberó {1}", mac, lease.Ip));
    }

    private void HandleDecline(DhcpPacket request, string mac)
    {
        var ip = request.GetAddressOption(DhcpOptionCode.RequestedIpAddress);
        if (ip is null || !InSubnet(ip)) return;
        MarkDeclined(ip, L.T("rechazada por {0}", mac));
        Write(L.T("DECLINE de {0}: {1} está en uso en la red.", mac, ip));
    }

    private DhcpReply? HandleInform(DhcpPacket request, string mac)
    {
        // Only answer hosts of our own subnet, so the server cannot be used to send packets elsewhere.
        if (request.CiAddr.Equals(IPAddress.Any) || !InSubnet(request.CiAddr)) return null;
        Write(L.T("INFORM de {0} ({1}) → ACK con opciones", mac, request.CiAddr));
        var reply = BuildReply(request, DhcpMessageType.Ack, IPAddress.Any, includeLease: false);
        return reply with { Destination = new IPEndPoint(request.CiAddr, ClientPort) };
    }

    /// <summary>Chooses an address for a client: reservation, previous lease, requested address, then first free.</summary>
    private IPAddress? PickAddress(string mac, IPAddress? requested, HashSet<uint> skip)
    {
        if (_reservedByMac.TryGetValue(mac, out var reserved)) return reserved;

        var now = _clock();
        var previous = _leases.GetByMac(mac);
        if (previous is not null && IpUtil.TryParse(previous.Ip, out var prevIp) && InPool(prevIp)
            && !skip.Contains(IpUtil.ToUInt32(prevIp)) && IsFreeFor(mac, prevIp, now))
            return prevIp;

        if (requested is not null && InPool(requested) && !skip.Contains(IpUtil.ToUInt32(requested)) && IsFreeFor(mac, requested, now))
            return requested;

        // Prefer addresses never used, then the one that expired longest ago.
        IPAddress? fallback = null;
        DateTimeOffset fallbackExpiry = DateTimeOffset.MaxValue;
        for (var v = _poolStart; v <= _poolEnd && v >= _poolStart; v++)
        {
            if (skip.Contains(v)) continue;
            var ip = IpUtil.ToAddress(v);
            if (!IsFreeFor(mac, ip, now)) continue;
            var lease = _leases.GetByIp(ip.ToString());
            if (lease is null) return ip;
            if (lease.Expires < fallbackExpiry) { fallback = ip; fallbackExpiry = lease.Expires; }
        }
        return fallback;
    }

    private bool IsFreeFor(string mac, IPAddress ip, DateTimeOffset now)
    {
        var v = IpUtil.ToUInt32(ip);
        if (ip.Equals(_server) || IsRouter(ip) || !InSubnet(ip) || IsNetworkOrBroadcast(v)) return false;
        if (_reservedByIp.TryGetValue(v, out var owner) && owner != mac) return false;
        var lease = _leases.GetByIp(ip.ToString());
        if (lease is null) return true;
        if (lease.State == LeaseState.Declined) return lease.Expires <= now;
        return lease.Mac == mac || lease.Expires <= now;
    }

    private bool IsAllowed(string mac, IPAddress ip)
    {
        if (_reservedByMac.TryGetValue(mac, out var reserved)) return reserved.Equals(ip);
        return InPool(ip) && IsFreeFor(mac, ip, _clock());
    }

    private void MarkDeclined(IPAddress ip, string reason)
    {
        var now = _clock();
        _leases.Upsert(new Lease
        {
            Ip = ip.ToString(),
            Mac = "",
            HostName = reason,
            State = LeaseState.Declined,
            Start = now,
            Expires = now + DeclineHold,
        });
    }

    private DhcpReply BuildReply(DhcpPacket request, DhcpMessageType type, IPAddress yiaddr, bool includeLease)
    {
        var reply = NewReply(request, type);
        reply.YiAddr = yiaddr;
        reply.CiAddr = type == DhcpMessageType.Ack ? request.CiAddr : IPAddress.Any;
        reply.SiAddr = _server;

        if (includeLease)
        {
            var t = (uint)_config.LeaseTimeSeconds;
            reply.SetOption(DhcpOptionCode.IpAddressLeaseTime, t);
            reply.SetOption(DhcpOptionCode.RenewalTime, t / 2);
            reply.SetOption(DhcpOptionCode.RebindingTime, (uint)(t * 7L / 8));
        }
        reply.SetOption(DhcpOptionCode.SubnetMask, _mask);
        reply.SetOption(DhcpOptionCode.BroadcastAddress, IpUtil.Broadcast(_server, _mask));
        if (IpUtil.TryParse(_config.Router, out var router))
            reply.SetOption(DhcpOptionCode.Router, router);
        var dns = _config.DnsServers.Select(d => IpUtil.TryParse(d, out var a) ? a : null).OfType<IPAddress>().ToList();
        if (dns.Count > 0) reply.SetOption(DhcpOptionCode.DomainNameServer, dns);
        if (!string.IsNullOrWhiteSpace(_config.DomainName))
            reply.SetOption(DhcpOptionCode.DomainName, _config.DomainName.Trim());

        return new DhcpReply(reply, Destination(request, reply));
    }

    private DhcpReply BuildNak(DhcpPacket request)
    {
        var reply = NewReply(request, DhcpMessageType.Nak);
        if (!request.GiAddr.Equals(IPAddress.Any)) reply.Flags |= 0x8000;
        var dest = request.GiAddr.Equals(IPAddress.Any)
            ? new IPEndPoint(IPAddress.Broadcast, ClientPort)
            : new IPEndPoint(request.GiAddr, ServerPort);
        return new DhcpReply(reply, dest);
    }

    private DhcpPacket NewReply(DhcpPacket request, DhcpMessageType type)
    {
        var reply = new DhcpPacket
        {
            Op = DhcpPacket.BootReply,
            HType = request.HType,
            HLen = request.HLen,
            Xid = request.Xid,
            Flags = request.Flags,
            GiAddr = request.GiAddr,
            ChAddr = (byte[])request.ChAddr.Clone(),
        };
        reply.MessageType = type;
        reply.SetOption(DhcpOptionCode.ServerIdentifier, _server);
        var clientId = request.GetOption(DhcpOptionCode.ClientIdentifier);
        if (clientId is not null && type != DhcpMessageType.Nak) reply.SetOption(DhcpOptionCode.ClientIdentifier, clientId);
        return reply;
    }

    /// <summary>RFC 2131 §4.1: relay agent, then unicast to a configured client, otherwise broadcast.</summary>
    private static IPEndPoint Destination(DhcpPacket request, DhcpPacket reply)
    {
        if (!request.GiAddr.Equals(IPAddress.Any)) return new IPEndPoint(request.GiAddr, ServerPort);
        if (!request.CiAddr.Equals(IPAddress.Any)) return new IPEndPoint(request.CiAddr, ClientPort);
        // Unicasting to yiaddr would need an ARP entry for an address the client does not have yet,
        // so broadcast; every client accepts that.
        return new IPEndPoint(IPAddress.Broadcast, ClientPort);
    }

    private bool InPool(IPAddress ip)
    {
        var v = IpUtil.ToUInt32(ip);
        return v >= _poolStart && v <= _poolEnd;
    }

    private bool InSubnet(IPAddress ip) => IpUtil.SameSubnet(ip, _server, _mask);

    private bool IsRouter(IPAddress ip) => IpUtil.TryParse(_config.Router, out var r) && r.Equals(ip);

    private bool IsNetworkOrBroadcast(uint v)
    {
        var m = IpUtil.ToUInt32(_mask);
        return v == (v & m) || v == ((v & m) | ~m);
    }

    private void Write(string message) => Log?.Invoke(message);

    /// <summary>Option 12 is chosen by the client, so it is reduced to a safe host name.</summary>
    private static string? ClientHostName(DhcpPacket request)
    {
        var raw = request.GetStringOption(DhcpOptionCode.HostName);
        if (raw is null) return null;
        var clean = TextSafety.HostName(raw);
        return clean.Length > 0 ? clean : null;
    }

    internal static string FormatDuration(TimeSpan t) =>
        t.TotalDays >= 1 && t.TotalHours % 24 == 0 ? $"{t.TotalDays:0} d"
        : t.TotalHours >= 1 && t.TotalMinutes % 60 == 0 ? $"{t.TotalHours:0} h"
        : $"{t.TotalMinutes:0} min";
}

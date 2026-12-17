using System.Net;
using IpDash.Core.Dhcp;

namespace IpDash.Core.Tests;

public class DhcpEngineTests
{
    private static readonly byte[] MacA = [0x00, 0x11, 0x22, 0x33, 0x44, 0x55];
    private static readonly byte[] MacB = [0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB];
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static DhcpServerConfig Config() => new()
    {
        ServerAddress = "192.168.50.1",
        PoolStart = "192.168.50.100",
        PoolEnd = "192.168.50.102",
        SubnetMask = "255.255.255.0",
        Router = "192.168.50.1",
        DnsServers = ["8.8.8.8", "1.1.1.1"],
        DomainName = "lab.local",
        LeaseTimeSeconds = 3600,
        PingBeforeOffer = false,
    };

    private DhcpEngine Engine(DhcpServerConfig? config = null, LeaseStore? store = null,
        Func<IPAddress, CancellationToken, Task<bool>>? probe = null) =>
        new(config ?? Config(), store ?? new LeaseStore(), () => _now, probe);

    private static DhcpPacket Client(DhcpMessageType type, byte[] mac, uint xid = 0x1234)
    {
        var p = new DhcpPacket { Op = DhcpPacket.BootRequest, Xid = xid };
        Array.Copy(mac, p.ChAddr, 6);
        p.MessageType = type;
        return p;
    }

    private static DhcpPacket RoundTrip(DhcpPacket p)
    {
        Assert.True(DhcpPacket.TryParse(p.ToBytes(), out var parsed));
        return parsed;
    }

    private async Task<IPAddress> Lease(DhcpEngine engine, byte[] mac)
    {
        var offer = await engine.HandleAsync(RoundTrip(Client(DhcpMessageType.Discover, mac)));
        Assert.NotNull(offer);
        var request = Client(DhcpMessageType.Request, mac);
        request.SetOption(DhcpOptionCode.ServerIdentifier, IPAddress.Parse("192.168.50.1"));
        request.SetOption(DhcpOptionCode.RequestedIpAddress, offer.Packet.YiAddr);
        var ack = await engine.HandleAsync(RoundTrip(request));
        Assert.Equal(DhcpMessageType.Ack, ack!.Packet.MessageType);
        return ack.Packet.YiAddr;
    }

    [Fact]
    public async Task Discover_gets_offer_with_options()
    {
        var reply = await Engine().HandleAsync(RoundTrip(Client(DhcpMessageType.Discover, MacA)));

        Assert.NotNull(reply);
        var offer = RoundTrip(reply.Packet);
        Assert.Equal(DhcpMessageType.Offer, offer.MessageType);
        Assert.Equal(0x1234u, offer.Xid);
        Assert.Equal("192.168.50.100", offer.YiAddr.ToString());
        Assert.Equal("255.255.255.0", offer.GetAddressOption(DhcpOptionCode.SubnetMask)!.ToString());
        Assert.Equal("192.168.50.1", offer.GetAddressOption(DhcpOptionCode.Router)!.ToString());
        Assert.Equal("192.168.50.1", offer.GetAddressOption(DhcpOptionCode.ServerIdentifier)!.ToString());
        Assert.Equal(new byte[] { 8, 8, 8, 8, 1, 1, 1, 1 }, offer.GetOption(DhcpOptionCode.DomainNameServer));
        Assert.Equal("lab.local", offer.GetStringOption(DhcpOptionCode.DomainName));
        Assert.Equal(new byte[] { 0, 0, 0x0E, 0x10 }, offer.GetOption(DhcpOptionCode.IpAddressLeaseTime));
        Assert.Equal(new IPEndPoint(IPAddress.Broadcast, 68), reply.Destination);
    }

    [Fact]
    public async Task Full_handshake_binds_lease()
    {
        var store = new LeaseStore();
        var ip = await Lease(Engine(store: store), MacA);

        var lease = Assert.Single(store.Snapshot());
        Assert.Equal(ip.ToString(), lease.Ip);
        Assert.Equal("00:11:22:33:44:55", lease.Mac);
        Assert.Equal(LeaseState.Bound, lease.State);
        Assert.Equal(_now.AddHours(1), lease.Expires);
    }

    [Fact]
    public async Task Clients_get_distinct_addresses_and_same_client_keeps_its_address()
    {
        var engine = Engine();
        var a = await Lease(engine, MacA);
        var b = await Lease(engine, MacB);
        Assert.NotEqual(a, b);
        Assert.Equal(a, await Lease(engine, MacA));
    }

    [Fact]
    public async Task Pool_exhaustion_gives_no_offer()
    {
        var engine = Engine();
        for (byte i = 1; i <= 3; i++) await Lease(engine, [0, 0, 0, 0, 0, i]);
        Assert.Null(await engine.HandleAsync(Client(DhcpMessageType.Discover, [0, 0, 0, 0, 0, 9])));
    }

    [Fact]
    public async Task Expired_lease_is_reused()
    {
        var engine = Engine();
        for (byte i = 1; i <= 3; i++) await Lease(engine, [0, 0, 0, 0, 0, i]);
        _now = _now.AddHours(2);
        var ip = await Lease(engine, [0, 0, 0, 0, 0, 9]);
        Assert.Equal("192.168.50.100", ip.ToString());
    }

    [Fact]
    public async Task Reservation_is_honored_and_not_given_to_others()
    {
        var config = Config();
        config.PoolStart = "192.168.50.100";
        config.PoolEnd = "192.168.50.100";
        config.Reservations.Add(new DhcpReservation { Mac = "00-11-22-33-44-55", Ip = "192.168.50.10" });
        config.Reservations.Add(new DhcpReservation { Mac = "aa:aa:aa:aa:aa:aa", Ip = "192.168.50.100" });
        var engine = Engine(config);

        Assert.Equal("192.168.50.10", (await Lease(engine, MacA)).ToString());
        Assert.Null(await engine.HandleAsync(Client(DhcpMessageType.Discover, MacB)));
    }

    [Fact]
    public async Task Request_for_address_owned_by_other_client_is_naked()
    {
        var engine = Engine();
        var a = await Lease(engine, MacA);

        var request = Client(DhcpMessageType.Request, MacB);
        request.SetOption(DhcpOptionCode.RequestedIpAddress, a);
        var reply = await engine.HandleAsync(request);

        Assert.Equal(DhcpMessageType.Nak, reply!.Packet.MessageType);
        Assert.Equal(new IPEndPoint(IPAddress.Broadcast, 68), reply.Destination);
    }

    [Fact]
    public async Task Request_to_other_server_is_ignored_and_frees_offer()
    {
        var store = new LeaseStore();
        var engine = Engine(store: store);
        await engine.HandleAsync(Client(DhcpMessageType.Discover, MacA));
        Assert.Single(store.Snapshot());

        var request = Client(DhcpMessageType.Request, MacA);
        request.SetOption(DhcpOptionCode.ServerIdentifier, IPAddress.Parse("192.168.50.254"));
        request.SetOption(DhcpOptionCode.RequestedIpAddress, IPAddress.Parse("192.168.50.250"));
        Assert.Null(await engine.HandleAsync(request));
        Assert.Empty(store.Snapshot());
    }

    [Fact]
    public async Task Renewal_is_unicast_to_client()
    {
        var engine = Engine();
        var ip = await Lease(engine, MacA);
        _now = _now.AddMinutes(30);

        var renew = Client(DhcpMessageType.Request, MacA);
        renew.CiAddr = ip;
        var reply = await engine.HandleAsync(renew);

        Assert.Equal(DhcpMessageType.Ack, reply!.Packet.MessageType);
        Assert.Equal(new IPEndPoint(ip, 68), reply.Destination);
    }

    [Fact]
    public async Task Release_frees_address_for_others()
    {
        var config = Config();
        config.PoolEnd = config.PoolStart;
        var engine = Engine(config);
        var ip = await Lease(engine, MacA);

        var release = Client(DhcpMessageType.Release, MacA);
        release.CiAddr = ip;
        await engine.HandleAsync(release);

        Assert.Equal(ip, await Lease(engine, MacB));
    }

    [Fact]
    public async Task Decline_blocks_address_temporarily()
    {
        var engine = Engine();
        var ip = await Lease(engine, MacA);
        var decline = Client(DhcpMessageType.Decline, MacA);
        decline.SetOption(DhcpOptionCode.RequestedIpAddress, ip);
        await engine.HandleAsync(decline);

        Assert.NotEqual(ip, await Lease(engine, MacA));
    }

    [Fact]
    public async Task Address_answering_ping_is_skipped()
    {
        var config = Config();
        config.PingBeforeOffer = true;
        var engine = Engine(config, probe: (ip, _) => Task.FromResult(ip.ToString() == "192.168.50.100"));

        var reply = await engine.HandleAsync(Client(DhcpMessageType.Discover, MacA));
        Assert.Equal("192.168.50.101", reply!.Packet.YiAddr.ToString());
    }

    [Fact]
    public async Task Relayed_request_goes_back_to_relay()
    {
        var discover = Client(DhcpMessageType.Discover, MacA);
        discover.GiAddr = IPAddress.Parse("192.168.50.254");
        Assert.Null(await Engine().HandleAsync(discover)); // ignored unless enabled
        var config = Config();
        config.AllowRelayAgents = true;
        var reply = await Engine(config).HandleAsync(discover);
        Assert.Equal(new IPEndPoint(IPAddress.Parse("192.168.50.254"), 67), reply!.Destination);
    }

    [Fact]
    public async Task Hostile_hostname_is_sanitized()
    {
        var store = new LeaseStore();
        var discover = Client(DhcpMessageType.Discover, MacA);
        discover.SetOption(DhcpOptionCode.HostName, "=cmd|' /C calc'!A0\u0007" + new string('x', 300));
        await Engine(store: store).HandleAsync(RoundTrip(discover));
        var name = Assert.Single(store.Snapshot()).HostName;
        Assert.True(name.Length <= 63);
        Assert.DoesNotContain(name, c => !char.IsLetterOrDigit(c) && c is not ('-' or '_' or '.'));
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x01, 0x00, 0x5E, 0x00, 0x00, 0x01 })]
    public async Task Bogus_macs_are_ignored(byte[] mac) =>
        Assert.Null(await Engine().HandleAsync(Client(DhcpMessageType.Discover, mac)));

    [Fact]
    public void Rate_limiter_caps_floods()
    {
        var limiter = new RateLimiter(globalPerSecond: 100, globalBurst: 200, perClientPerSecond: 5, perClientBurst: 20);
        var now = DateTimeOffset.UnixEpoch;
        Assert.Equal(20, Enumerable.Range(0, 100).Count(_ => limiter.TryAcquire("aa", now)));
        Assert.True(limiter.TryAcquire("bb", now));
        Assert.True(limiter.TryAcquire("aa", now.AddSeconds(1)));
        var many = Enumerable.Range(0, 1000).Count(i => limiter.TryAcquire($"m{i}", now));
        Assert.True(many < 200);
    }

    [Fact]
    public void Invalid_config_is_rejected()
    {
        var config = Config();
        config.PoolStart = "10.0.0.10";
        config.Reservations.Add(new DhcpReservation { Mac = "zz", Ip = "192.168.50.5" });
        var errors = config.Validate();
        Assert.Contains(errors, e => e.Contains("subred"));
        Assert.Contains(errors, e => e.Contains("MAC"));
        Assert.Throws<ArgumentException>(() => Engine(config));
    }
}

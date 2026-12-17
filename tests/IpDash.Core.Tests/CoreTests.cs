using System.Net;
using IpDash.Core.Dhcp;
using IpDash.Core.Net;

namespace IpDash.Core.Tests;

public class CoreTests
{
    [Theory]
    [InlineData("255.255.255.0", true, 24)]
    [InlineData("255.255.0.0", true, 16)]
    [InlineData("255.255.255.252", true, 30)]
    [InlineData("255.0.255.0", false, 0)]
    public void Masks(string mask, bool valid, int prefix)
    {
        var m = IPAddress.Parse(mask);
        Assert.Equal(valid, IpUtil.IsValidMask(m));
        if (valid)
        {
            Assert.Equal(prefix, IpUtil.PrefixLength(m));
            Assert.Equal(m, IpUtil.MaskFromPrefix(prefix));
        }
    }

    [Theory]
    [InlineData("10.1", false)]
    [InlineData("::1", false)]
    [InlineData("192.168.1.300", false)]
    [InlineData(" 192.168.1.30 ", true)]
    public void Parse(string text, bool ok) => Assert.Equal(ok, IpUtil.TryParse(text, out _));

    [Theory]
    [InlineData("00-11-22-aa-bb-cc", "00:11:22:AA:BB:CC")]
    [InlineData("0011.22aa.bbcc", "00:11:22:AA:BB:CC")]
    [InlineData("001122AABBCC", "00:11:22:AA:BB:CC")]
    public void Mac_normalization(string input, string expected)
    {
        Assert.True(DhcpPacket.TryNormalizeMac(input, out var mac));
        Assert.Equal(expected, mac);
    }

    [Fact]
    public void Packet_rejects_garbage() => Assert.False(DhcpPacket.TryParse(new byte[100], out _));

    [Fact]
    public void Long_options_survive_round_trip()
    {
        var p = new DhcpPacket { Op = DhcpPacket.BootReply, MessageType = DhcpMessageType.Ack };
        var big = Enumerable.Range(0, 600).Select(i => (byte)i).ToArray();
        p.SetOption(DhcpOptionCode.VendorClassIdentifier, big);
        Assert.True(DhcpPacket.TryParse(p.ToBytes(), out var parsed));
        Assert.Equal(big, parsed.GetOption(DhcpOptionCode.VendorClassIdentifier));
    }

    [Fact]
    public void Static_profile_netsh_commands()
    {
        var profile = new IpProfile
        {
            Address = "192.168.1.10", SubnetMask = "255.255.255.0", Gateway = "192.168.1.1",
            DnsServers = ["1.1.1.1", "8.8.8.8"], DnsFromDhcp = false,
        };
        var cmds = AdapterService.BuildNetshCommands(12, profile).Select(c => string.Join(' ', c)).ToList();
        Assert.Equal(
        [
            "interface ipv4 set address name=12 source=static address=192.168.1.10 mask=255.255.255.0 gateway=192.168.1.1",
            "interface ipv4 set dnsservers name=12 source=static address=1.1.1.1 register=primary validate=no",
            "interface ipv4 add dnsservers name=12 address=8.8.8.8 index=2 validate=no",
        ], cmds);
    }

    [Fact]
    public void Dhcp_profile_netsh_commands()
    {
        var cmds = AdapterService.BuildNetshCommands(7, new IpProfile { UseDhcp = true }).Select(c => string.Join(' ', c)).ToList();
        Assert.Equal(["interface ipv4 set address name=7 source=dhcp", "interface ipv4 set dnsservers name=7 source=dhcp"], cmds);
    }

    [Theory]
    [InlineData("192.168.1.10", "255.255.255.0", "192.168.1.1", true)]
    [InlineData("192.168.1.10", "255.255.255.0", "10.0.0.1", false)]
    [InlineData("192.168.1.0", "255.255.255.0", "", false)]
    [InlineData("192.168.1.10", "255.0.255.0", "", false)]
    public void Profile_validation(string ip, string mask, string gw, bool valid)
    {
        var p = new IpProfile { Address = ip, SubnetMask = mask, Gateway = gw };
        Assert.Equal(valid, p.Validate().Count == 0);
    }

    [Fact]
    public void Lease_store_persists()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ipdash-{Guid.NewGuid():N}", "leases.json");
        var store = new LeaseStore(path);
        store.Upsert(new Lease { Ip = "192.168.50.100", Mac = "00:11:22:33:44:55", State = LeaseState.Bound });
        var reloaded = new LeaseStore(path);
        Assert.Equal("00:11:22:33:44:55", Assert.Single(reloaded.Snapshot()).Mac);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}

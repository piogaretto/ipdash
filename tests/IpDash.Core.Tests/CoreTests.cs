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
    [InlineData("010.1.1.1", false)]
    [InlineData("0x7f.0.0.1", false)]
    [InlineData("1.2.3.4 gateway=none", false)]
    [InlineData("1.2.3.4\"", false)]
    [InlineData("1.2.3.4.5", false)]
    [InlineData("0.0.0.0", true)]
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

    [Theory]
    [InlineData("=SUM(1)", "\"'=SUM(1)\"")]
    [InlineData("-2+3", "\"'-2+3\"")]
    [InlineData("pc \"uno\"", "\"pc \"\"uno\"\"\"")]
    public void Csv_fields_are_neutralized(string input, string expected) => Assert.Equal(expected, TextSafety.CsvField(input));

    [Fact]
    public void Random_bytes_never_crash_the_parser()
    {
        var rng = new Random(1234);
        for (var i = 0; i < 20000; i++)
        {
            var data = new byte[rng.Next(0, 700)];
            rng.NextBytes(data);
            if (data.Length >= 240 && rng.Next(2) == 0) { data[236] = 99; data[237] = 130; data[238] = 83; data[239] = 99; }
            if (DhcpPacket.TryParse(data, out var p)) _ = p.ToBytes();
        }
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
        store.Flush();
        var reloaded = new LeaseStore(path);
        Assert.Equal("00:11:22:33:44:55", Assert.Single(reloaded.Snapshot()).Mac);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}

public class ScanTests
{
    [Theory]
    [InlineData("192.168.1.0/24", "192.168.1.1", "192.168.1.254")]
    [InlineData("10.0.0.5-10.0.0.9", "10.0.0.5", "10.0.0.9")]
    [InlineData("192.168.1.10-50", "192.168.1.10", "192.168.1.50")]
    [InlineData("172.16.0.7", "172.16.0.7", "172.16.0.7")]
    public void Ranges_parse(string text, string first, string last)
    {
        Assert.True(IpDash.Core.Scan.NetworkScanner.TryParseRange(text, out var a, out var b, out _));
        Assert.Equal(first, IpUtil.ToAddress(a).ToString());
        Assert.Equal(last, IpUtil.ToAddress(b).ToString());
    }

    [Theory]
    [InlineData("10.0.0.0/8")]
    [InlineData("10.0.0.9-10.0.0.1")]
    [InlineData("hola")]
    public void Bad_ranges_fail(string text) =>
        Assert.False(IpDash.Core.Scan.NetworkScanner.TryParseRange(text, out _, out _, out _));

    [Fact]
    public void Suggested_range_caps_large_subnets()
    {
        Assert.Equal("192.168.1.0/24", IpDash.Core.Scan.NetworkScanner.SuggestRange("192.168.1.37", "255.255.255.0"));
        Assert.Equal("10.20.16.0/20", IpDash.Core.Scan.NetworkScanner.SuggestRange("10.20.30.40", "255.0.0.0"));
    }

    [Fact]
    public void Oui_csv_lookup()
    {
        var db = new IpDash.Core.Scan.OuiDatabase(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv"));
        db.Load("Registry,Assignment,Organization Name,Organization Address\r\nMA-L,001A2B,\"Acme, Inc.\",\"Street 1\"\r\n");
        Assert.Equal("Acme, Inc.", db.Lookup("00:1A:2B:33:44:55"));
        Assert.Equal("", db.Lookup("00:11:22:33:44:55"));
        Assert.Equal("(MAC aleatoria / local)", db.Lookup("DA:11:22:33:44:55"));
    }

    [Fact]
    public void Gateway_suggestion()
    {
        Assert.Equal("192.168.5.1", IpConflictDetector.SuggestGateway(IPAddress.Parse("192.168.5.20"), IPAddress.Parse("255.255.255.0"))!.ToString());
        Assert.Null(IpConflictDetector.SuggestGateway(IPAddress.Parse("192.168.5.1"), IPAddress.Parse("255.255.255.0")));
    }
}

public class ScannerIntegrationTests
{
    [Fact]
    public async Task Finds_this_computer()
    {
        var found = new List<IpDash.Core.Scan.ScanResult>();
        var options = new IpDash.Core.Scan.ScanOptions { ResolveNames = false, PingTimeoutMs = 300, LocalAddresses = ["127.0.0.1"] };
        var first = IpUtil.ToUInt32(IPAddress.Parse("127.0.0.1"));
        await new IpDash.Core.Scan.NetworkScanner().ScanAsync(first, first + 1, options, r => { lock (found) found.Add(r); });
        Assert.Contains(found, r => r.Ip == "127.0.0.1" && r.IsThisComputer);
    }
}

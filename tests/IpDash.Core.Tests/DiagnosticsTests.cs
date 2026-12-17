using IpDash.Core.Diagnostics;

namespace IpDash.Core.Tests;

public class DiagnosticsTests
{
    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("google.com", true)]
    [InlineData("router-1.lab.local", true)]
    [InlineData("2001:4860:4860::8888", true)]
    [InlineData("", false)]
    [InlineData("google.com; calc", false)]
    [InlineData("-oProxyCommand=x", false)]
    [InlineData("a..b", false)]
    [InlineData("010.1.1.1", false)]
    public void Host_validation(string host, bool ok) => Assert.Equal(ok, HostInput.IsValid(host, out _));

    [Fact]
    public void Ports_parse_and_limit()
    {
        Assert.True(HostInput.TryParsePorts("443, 80,8000-8002,80", out var ports, out _));
        Assert.Equal([80, 443, 8000, 8001, 8002], ports);
        Assert.False(HostInput.TryParsePorts("1-65535", out _, out _));
        Assert.False(HostInput.TryParsePorts("0", out _, out _));
        Assert.False(HostInput.TryParsePorts("90-80", out _, out _));
        Assert.False(HostInput.TryParsePorts("http", out _, out _));
    }

    private static byte[] Response(ushort id, byte[] answer, int ancount = 1)
    {
        var q = DnsClient.BuildQuery(id, "example.com", DnsType.A);
        q[2] = 0x81; q[3] = 0x80; // response, RD, RA
        q[7] = (byte)ancount;
        return [.. q, .. answer];
    }

    [Fact]
    public void Parses_compressed_answer()
    {
        // name = pointer to offset 12 (the question name), type A, class IN, ttl 300, rdlen 4, 93.184.216.34
        byte[] answer = [0xC0, 12, 0, 1, 0, 1, 0, 0, 1, 44, 0, 4, 93, 184, 216, 34];
        var (rcode, records) = DnsClient.Parse(Response(7, answer), 7);
        Assert.Equal(0, rcode);
        var r = Assert.Single(records);
        Assert.Equal("example.com", r.Name);
        Assert.Equal("93.184.216.34", r.Data);
        Assert.Equal(300u, r.Ttl);
    }

    [Fact]
    public void Rejects_pointer_loops_and_overruns()
    {
        // Pointer to itself.
        byte[] self = [0xC0, 29, 0, 1, 0, 1, 0, 0, 0, 1, 0, 4, 1, 2, 3, 4];
        Assert.Throws<InvalidDataException>(() => DnsClient.Parse(Response(1, self), 1));
        // rdlength beyond the message.
        byte[] overrun = [0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 1, 0xFF, 0xFF, 1, 2];
        Assert.Throws<InvalidDataException>(() => DnsClient.Parse(Response(1, overrun), 1));
        // Wrong transaction id.
        Assert.Throws<InvalidDataException>(() => DnsClient.Parse(Response(2, []), 3));
    }

    [Fact]
    public void Random_responses_never_crash()
    {
        var rng = new Random(42);
        var baseMsg = Response(9, [0xC0, 12, 0, 1, 0, 1, 0, 0, 1, 44, 0, 4, 1, 2, 3, 4]);
        for (var i = 0; i < 20000; i++)
        {
            var msg = (byte[])baseMsg.Clone();
            if (rng.Next(3) == 0) Array.Resize(ref msg, rng.Next(0, msg.Length + 40));
            for (var k = rng.Next(1, 8); k > 0 && msg.Length > 2; k--) msg[rng.Next(2, msg.Length)] = (byte)rng.Next(256);
            try { DnsClient.Parse(msg, 9); }
            catch (InvalidDataException) { }
        }
    }

    [Fact]
    public void Query_rejects_bad_names()
    {
        Assert.Throws<ArgumentException>(() => DnsClient.BuildQuery(1, "bad name.com", DnsType.A));
        Assert.Throws<ArgumentException>(() => DnsClient.BuildQuery(1, new string('a', 64) + ".com", DnsType.A));
    }

    [Fact]
    public void Reverse_names()
    {
        Assert.Equal("4.3.2.1.in-addr.arpa", DnsClient.ReverseName(System.Net.IPAddress.Parse("1.2.3.4")));
    }
}

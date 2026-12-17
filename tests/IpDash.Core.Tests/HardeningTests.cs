using IpDash.Core.Net;
using IpDash.Core.Scan;
using Xunit;

namespace IpDash.Core.Tests;

public class HardeningTests
{
    [Theory]
    [InlineData("https://standards-oui.ieee.org/oui/oui.csv", true)]
    [InlineData("https://ieee.org/x.csv", true)]
    [InlineData("http://standards-oui.ieee.org/oui/oui.csv", false)]
    [InlineData("https://standards-oui.ieee.org:8443/oui.csv", false)]
    [InlineData("https://ieee.org.evil.example/oui.csv", false)]
    [InlineData("https://evilieee.org/oui.csv", false)]
    public void Vendor_list_only_from_ieee_over_https(string url, bool trusted) =>
        Assert.Equal(trusted, OuiDatabase.IsTrustedSource(new Uri(url)));

    [Fact]
    public void Printable_drops_bidi_and_zero_width_characters()
    {
        // U+202E (right-to-left override) and U+200B (zero-width space) can make text look like something else.
        Assert.Equal("Acmeexe.txt", TextSafety.Printable("Acme\u202Eexe.txt\u200B"));
    }
}

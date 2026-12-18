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

public class SettingsTests
{
    [Fact]
    public void Pending_adapter_restore_survives_a_restart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ipdash-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IpDash.Core.Settings.SettingsStore(dir);
            store.Prepare();
            var settings = new IpDash.Core.Settings.AppSettings
            {
                PendingRestore = new IpDash.Core.Settings.AdapterRestore
                {
                    AdapterId = "{abc}", AdapterName = "Ethernet", ServerAddress = "192.168.50.1",
                    Previous = new IpProfile { UseDhcp = true, DnsFromDhcp = true },
                },
            };
            store.Save(settings);
            var loaded = store.Load();
            Assert.True(loaded.RestoreAdapterOnStop);
            Assert.NotNull(loaded.PendingRestore);
            Assert.Equal("192.168.50.1", loaded.PendingRestore!.ServerAddress);
            Assert.True(loaded.PendingRestore.Previous.UseDhcp);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}

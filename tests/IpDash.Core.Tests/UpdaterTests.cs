using IpDash.Core.Update;
using Xunit;

namespace IpDash.Core.Tests;

public class UpdaterTests
{
    [Theory]
    [InlineData("0.8.0", "0.7.0", 1)]
    [InlineData("0.8.0-beta.1", "0.7.0", 1)]
    [InlineData("0.8.0", "0.8.0-beta.1", 1)]
    [InlineData("0.8.0-beta.2", "0.8.0-beta.10", -1)]
    [InlineData("0.8.0-beta.1", "0.8.0-beta.1", 0)]
    [InlineData("1.0.0", "0.99.99", 1)]
    [InlineData("garbage", "0.1.0", -1)]
    public void Versions_compare_by_semver(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(Updater.CompareVersions(a, b)));

    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static string Release(string tag, bool draft = false, string exeUrl = "https://github.com/piogaretto/ipdash/releases/download/T/IpDash.exe") => $$"""
        {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":true,"html_url":"https://github.com/piogaretto/ipdash/releases/tag/{{tag}}",
         "assets":[{"name":"IpDash.exe","browser_download_url":"{{exeUrl}}"},
                   {"name":"SHA256SUMS.txt","browser_download_url":"https://github.com/piogaretto/ipdash/releases/download/T/SHA256SUMS.txt"}]}
        """;

    [Fact]
    public void Picks_the_newest_published_release()
    {
        var json = $"[{Release("v0.7.0-beta.1")},{Release("v0.9.0", draft: true)},{Release("v0.8.0-beta.1")},{Release("nightly")}]";
        Assert.Equal("v0.8.0-beta.1", Updater.PickLatest(json)!.Tag);
    }

    [Fact]
    public void Ignores_releases_whose_files_are_not_on_github()
    {
        var json = $"[{Release("v0.9.0", exeUrl: "https://evil.example/IpDash.exe")},{Release("v0.8.0")}]";
        Assert.Equal("v0.8.0", Updater.PickLatest(json)!.Tag);
    }

    [Theory]
    [InlineData("https://github.com/x", true)]
    [InlineData("https://objects.githubusercontent.com/x", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("http://github.com/x", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("https://evilgithubusercontent.com/x", false)]
    [InlineData("https://github.com:444/x", false)]
    public void Downloads_only_from_github_over_https(string url, bool ok) =>
        Assert.Equal(ok, Updater.IsTrustedHost(new Uri(url)));

    [Fact]
    public void Reads_the_expected_hash_from_the_checksum_list()
    {
        var sums = $"{Hash.Replace('a', 'b')}  IpDash_0.8.0.0_x64.msix\r\n{Hash.ToUpperInvariant()}  IpDash.exe\r\n";
        Assert.Equal(Hash, Updater.ExpectedHash(sums, "IpDash.exe"));
        Assert.Null(Updater.ExpectedHash(sums, "Other.exe"));
        Assert.Null(Updater.ExpectedHash("not-a-hash  IpDash.exe", "IpDash.exe"));
    }
}

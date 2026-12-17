using System.Text.RegularExpressions;
using IpDash.Core.Localization;

namespace IpDash.Core.Tests;

public class LocalizationTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "IpDash.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found");
    }

    /// <summary>Every text marked for translation in C# or XAML has an English entry.</summary>
    [Fact]
    public void Every_key_has_an_english_translation()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var keys = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains("obj")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"L\.T\(""((?:[^""\\]|\\.)*)"""))
                keys.Add(Regex.Unescape(m.Groups[1].Value));
        foreach (var file in Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains("obj")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\{l:T '((?:[^'\\]|\\.)*)'\}"))
                keys.Add(m.Groups[1].Value.Replace("\\'", "'"));

        Assert.True(keys.Count > 200);
        var missing = keys.Where(k => !Strings.English.ContainsKey(k) && Regex.IsMatch(k, "[a-zá-ú]{3}")
            && !Strings.English.ContainsKey(k) && k is not ("IpDash" or "Gateway" or "Leases" or "Ping" or "Cloudflare" or "Google" or "Quad9" or "lab.local"))
            .ToList();
        Assert.True(missing.Count == 0, "Sin traducción: " + string.Join(" | ", missing));
    }

    [Fact]
    public void Placeholders_match()
    {
        foreach (var (es, en) in Strings.English)
        {
            var a = Regex.Matches(es, @"\{\d+[^}]*\}").Select(m => m.Value).Order();
            var b = Regex.Matches(en, @"\{\d+[^}]*\}").Select(m => m.Value).Order();
            Assert.True(a.SequenceEqual(b), $"Marcadores distintos: '{es}' / '{en}'");
        }
    }

    [Fact]
    public void Switches_language()
    {
        try
        {
            L.SetLanguage("en");
            Assert.Equal("Stopped", L.T("Detenido"));
            Assert.Equal("Done: \"x\" now uses y.", L.T("Listo: \"{0}\" ahora usa {1}.", "x", "y"));
            Assert.Equal("texto sin traducir", L.T("texto sin traducir"));
        }
        finally
        {
            L.SetLanguage("es");
        }
        Assert.Equal("Detenido", L.T("Detenido"));
    }
}

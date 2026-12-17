using System.Text.Json;
using IpDash.Core.Dhcp;
using IpDash.Core.Net;

namespace IpDash.Core.Settings;

public sealed class AppSettings
{
    public DhcpServerConfig Dhcp { get; set; } = new();
    public List<IpProfile> Profiles { get; set; } = [];
}

/// <summary>Loads and saves settings and leases under %ProgramData%\IpDash.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Folder { get; }
    public string SettingsPath => Path.Combine(Folder, "settings.json");
    public string LeasesPath => Path.Combine(Folder, "leases.json");

    public SettingsStore(string? folder = null)
    {
        Folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "IpDash");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            File.Copy(SettingsPath, SettingsPath + ".bad", overwrite: true);
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Folder);
        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
        File.Move(tmp, SettingsPath, overwrite: true);
    }
}

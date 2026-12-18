using System.Text.Json;
using IpDash.Core.Dhcp;
using IpDash.Core.Net;

namespace IpDash.Core.Settings;

public sealed class AppSettings
{
    public DhcpServerConfig Dhcp { get; set; } = new();
    public List<IpProfile> Profiles { get; set; } = [];

    /// <summary>"auto" (follow Windows), "es" or "en".</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Closing the window keeps IpDash running in the notification area.</summary>
    public bool KeepInTray { get; set; } = true;

    /// <summary>DHCP page shows every option (true) or only server IP and range, with the rest automatic (false).</summary>
    public bool DhcpAdvanced { get; set; }

    /// <summary>Adapter that the tray menu acts on.</summary>
    public string TrayAdapterId { get; set; } = "";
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

    /// <summary>Creates the data folder with administrator-only write access. Returns a warning, if any.</summary>
    public string? Prepare()
    {
        if (OperatingSystem.IsWindows()) return SecureFolder.Ensure(Folder);
        Directory.CreateDirectory(Folder);
        return null;
    }

    public AppSettings Load()
    {
        try
        {
            // Settings are a few KB; refuse anything absurd instead of parsing it.
            if (File.Exists(SettingsPath) && new FileInfo(SettingsPath).Length < 1_000_000)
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

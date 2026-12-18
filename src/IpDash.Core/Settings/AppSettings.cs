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

    /// <summary>When the server stops, put back the adapter settings IpDash replaced to start it.</summary>
    public bool RestoreAdapterOnStop { get; set; } = true;

    /// <summary>Adapter settings to put back when the server stops (kept on disk in case IpDash is closed abruptly).</summary>
    public AdapterRestore? PendingRestore { get; set; }

    /// <summary>Adapter that the tray menu acts on.</summary>
    public string TrayAdapterId { get; set; } = "";
}

/// <summary>How an adapter was configured before IpDash gave it the DHCP server's address.</summary>
public sealed class AdapterRestore
{
    public string AdapterId { get; set; } = "";
    public string AdapterName { get; set; } = "";
    /// <summary>The address IpDash set; the old settings only come back if the adapter still has it.</summary>
    public string ServerAddress { get; set; } = "";
    public IpProfile Previous { get; set; } = new();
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

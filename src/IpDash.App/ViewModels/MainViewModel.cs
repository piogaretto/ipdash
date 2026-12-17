using System.Security.Principal;
using IpDash.Core.Dhcp;
using IpDash.Core.Settings;

namespace IpDash.App.ViewModels;

public sealed class MainViewModel
{
    private readonly SettingsStore _store = new();
    private readonly AppSettings _settings;
    private readonly LeaseStore _leases;

    public LogViewModel Log { get; } = new();
    public AdaptersViewModel Adapters { get; }
    public DhcpViewModel Dhcp { get; }
    public LeasesViewModel Leases { get; }
    public ScannerViewModel Scanner { get; }

    public bool IsAdmin { get; } = OperatingSystem.IsWindows()
        && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public string Version { get; } = typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "";

    public MainViewModel()
    {
        string? folderWarning = null;
        try { folderWarning = _store.Prepare(); }
        catch (Exception ex) { folderWarning = $"No se pudieron asegurar los permisos de {_store.Folder}: {ex.Message}"; }
        _settings = _store.Load();
        var leases = new LeaseStore(_store.LeasesPath);
        _leases = leases;

        Dhcp = new DhcpViewModel(_settings, Save, leases, Log);
        Adapters = new AdaptersViewModel(_settings, Save, Log);
        Scanner = new ScannerViewModel(_store.Folder, Dhcp, Log);
        Adapters.AdaptersChanged += (_, _) =>
        {
            Dhcp.UpdateAdapters(Adapters.Adapters);
            Scanner.UpdateAdapters([.. Adapters.Adapters]);
        };
        Dhcp.UpdateAdapters(Adapters.Adapters);
        Scanner.UpdateAdapters([.. Adapters.Adapters]);
        Dhcp.AdaptersModified += (_, _) => Adapters.Refresh();
        Leases = new LeasesViewModel(leases, Dhcp);

        if (folderWarning is not null) Log.Add(folderWarning);
        if (!IsAdmin) Log.Add("La app no tiene permisos de administrador: no podrá cambiar IPs ni servir DHCP.");
    }

    private void Save() => _store.Save(_settings);

    public async Task ShutdownAsync()
    {
        await Dhcp.StopAsync();
        _leases.Flush();
    }

    public string DataFolder => _store.Folder;
}

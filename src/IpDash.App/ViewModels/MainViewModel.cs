using IpDash.Core.Localization;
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
    public DiagnosticsViewModel Diagnostics { get; } = new();
    public UpdateViewModel Update { get; }

    public bool IsAdmin { get; } = OperatingSystem.IsWindows()
        && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public string VersionText => L.T("IpDash v{0} · Licencia MIT", Version);

    public string Version { get; } =
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MainViewModel).Assembly)
            ?.InformationalVersion ?? "").Split('+')[0];

    public MainViewModel()
    {
        string? folderWarning = null;
        try { folderWarning = _store.Prepare(); }
        catch (Exception ex) { folderWarning = L.T("No se pudieron asegurar los permisos de {0}: {1}", _store.Folder, ex.Message); }
        _settings = _store.Load();
        L.SetLanguage(_settings.Language);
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
        Dhcp.Leases = Leases;
        Update = new UpdateViewModel(Version, Log);
        // IpDash was closed without stopping the server: put the adapter back as it was.
        _ = Dhcp.RestoreAdapterAsync();

        if (folderWarning is not null) Log.Add(folderWarning);
        if (!IsAdmin) Log.Add(L.T("La app no tiene permisos de administrador: no podrá cambiar IPs ni servir DHCP."));
    }

    public void Save() => _store.Save(_settings);

    public AppSettings Settings => _settings;

    public IReadOnlyList<KeyValuePair<string, string>> Languages { get; } =
    [
        new("auto", L.T("Automático (Windows)")),
        new(L.Spanish, "Español"),
        new(L.English, "English"),
    ];

    public async Task ShutdownAsync()
    {
        await Dhcp.StopAsync();
        _leases.Flush();
    }

    public string DataFolder => _store.Folder;
}

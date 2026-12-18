using IpDash.Core.Localization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpDash.Core.Dhcp;
using IpDash.Core.Net;
using IpDash.Core.Settings;

namespace IpDash.App.ViewModels;

public partial class ReservationRow : ObservableObject
{
    [ObservableProperty] private string _mac = "";
    [ObservableProperty] private string _ip = "";
    [ObservableProperty] private string _name = "";
}

public partial class DhcpViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LeaseStore _leases;
    private readonly LogViewModel _log;
    private DhcpServer? _server;

    public ObservableCollection<AdapterInfo> Adapters { get; } = [];
    public ObservableCollection<ReservationRow> Reservations { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AdapterAddresses))] private AdapterInfo? _selectedAdapter;
    [ObservableProperty] private string _serverAddress = "";
    [ObservableProperty] private string _poolStart = "";
    [ObservableProperty] private string _poolEnd = "";
    [ObservableProperty] private string _subnetMask = "";
    [ObservableProperty] private string _router = "";
    [ObservableProperty] private string _dns1 = "";
    [ObservableProperty] private string _dns2 = "";
    [ObservableProperty] private string _domainName = "";
    [ObservableProperty] private string _leaseHours = "24";
    [ObservableProperty] private bool _pingBeforeOffer = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopped), nameof(StateText))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    private bool _isRunning;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasStatus))] private Wpf.Ui.Controls.InfoBarSeverity _statusSeverity;
    [ObservableProperty] private string _validationText = "";

    /// <summary>Basic mode: only adapter, server IP and range; mask, gateway, DNS and the rest are filled in automatically.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsBasic))] private bool _isAdvanced;
    public bool IsBasic { get => !IsAdvanced; set => IsAdvanced = !value; }

    partial void OnIsAdvancedChanged(bool value)
    {
        _settings.DhcpAdvanced = value;
        try { _saveSettings(); } catch (Exception ex) { Debug.WriteLine(ex); }
        if (!value) ApplyBasicDefaults();
    }

    /// <summary>Recommended values derived from the server IP. Leaves reservations alone.</summary>
    private void ApplyBasicDefaults()
    {
        if (!IpUtil.TryParse(ServerAddress, out var server)) return;
        // Keep the adapter's own mask when it already has this IP; otherwise a normal /24.
        var mask = SelectedAdapter?.Addresses.FirstOrDefault(x => x.Address == server.ToString())?.SubnetMask;
        if (!IpUtil.TryParse(mask, out var m) || !IpUtil.IsValidMask(m)) m = IpUtil.Parse("255.255.255.0");
        SubnetMask = m.ToString();
        Router = server.ToString();
        Dns1 = "8.8.8.8";
        Dns2 = "1.1.1.1";
        LeaseHours = "24";
        PingBeforeOffer = true;
        // Re-suggest the range unless the current one already fits the server's subnet (and leaves the server out).
        var fits = IpUtil.TryParse(PoolStart, out var a) && IpUtil.TryParse(PoolEnd, out var b)
            && IpUtil.SameSubnet(a, server, m) && IpUtil.SameSubnet(b, server, m)
            && IpUtil.ToUInt32(a) <= IpUtil.ToUInt32(b)
            && (IpUtil.ToUInt32(server) < IpUtil.ToUInt32(a) || IpUtil.ToUInt32(server) > IpUtil.ToUInt32(b));
        if (!fits) SuggestPool();
    }

    partial void OnServerAddressChanged(string value)
    {
        if (!_loading && IsBasic) ApplyBasicDefaults();
    }

    private bool _loading;

    /// <summary>0 = configuration, 1 = leases. Jumps to the leases once the server starts.</summary>
    [ObservableProperty] private int _selectedTab;

    /// <summary>The leases table shown inside the DHCP page.</summary>
    public LeasesViewModel? Leases { get; set; }

    public bool HasStatus
    {
        get => Status.Length > 0;
        set { if (!value) Status = ""; }
    }

    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public bool IsStopped => !IsRunning;
    public string StateText => IsRunning ? L.T("En ejecución en {0}", ServerAddress) : L.T("Detenido");
    public IEnumerable<string> AdapterAddresses => SelectedAdapter?.Addresses.Select(a => a.Address) ?? [];

    public DhcpViewModel(AppSettings settings, Action saveSettings, LeaseStore leases, LogViewModel log)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _leases = leases;
        _log = log;
        _loading = true;
        LoadFromConfig(settings.Dhcp);
        _isAdvanced = settings.DhcpAdvanced;
        _loading = false;
        Reservations.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ReservationsSummary));
    }

    public void UpdateAdapters(IEnumerable<AdapterInfo> adapters)
    {
        var selectedId = SelectedAdapter?.Id ?? _settings.Dhcp.InterfaceId;
        Adapters.Clear();
        foreach (var a in adapters) Adapters.Add(a);
        // Keep the current choice without overwriting the fields the user typed.
        _suppressAdapterFill = true;
        SelectedAdapter = Adapters.FirstOrDefault(a => a.Id == selectedId);
        _suppressAdapterFill = false;
    }

    private bool _suppressAdapterFill;

    partial void OnSelectedAdapterChanged(AdapterInfo? value)
    {
        if (_suppressAdapterFill || value is null) return;
        if (string.IsNullOrEmpty(value.PrimaryAddress) || value.PrimaryAddress.StartsWith("169.254.", StringComparison.Ordinal))
        {
            if (IsBasic)
            {
                // Nothing usable yet: propose a private network; "Iniciar" gives the adapter this IP.
                if (!IpUtil.TryParse(ServerAddress, out _)) ServerAddress = "192.168.50.1";
                else ApplyBasicDefaults();
                SetStatus(L.T("\"{0}\" no tiene IP todavía. Al iniciar, IpDash le pone la IP {1}.", value.Name, ServerAddress), Wpf.Ui.Controls.InfoBarSeverity.Informational);
                return;
            }
            SetStatus(L.T("\"{0}\" no tiene una IP utilizable. Asignale una IP fija en Adaptadores (por ejemplo 192.168.50.1 / 255.255.255.0).", value.Name), Wpf.Ui.Controls.InfoBarSeverity.Warning);
            return;
        }
        SubnetMask = value.PrimaryMask;
        ServerAddress = value.PrimaryAddress;
        if (value.DhcpEnabled)
            SetStatus(L.T("\"{0}\" obtiene su IP por DHCP. Para servir DHCP conviene que tenga IP fija.", value.Name), Wpf.Ui.Controls.InfoBarSeverity.Warning);
        else
            SetStatus("");
        SuggestPool();
    }

    /// <summary>Fills pool, gateway and DNS with sensible values for the server's subnet.</summary>
    [RelayCommand]
    private void SuggestPool()
    {
        if (!IpUtil.TryParse(ServerAddress, out var server) || !IpUtil.TryParse(SubnetMask, out var mask) || !IpUtil.IsValidMask(mask))
            return;
        var net = IpUtil.ToUInt32(IpUtil.Network(server, mask));
        var bcast = IpUtil.ToUInt32(IpUtil.Broadcast(server, mask));
        var size = bcast - net - 1;
        if (size < 4) return;

        uint start, end;
        if (size >= 254) { start = net + 100; end = Math.Min(net + 200, bcast - 1); }
        else { start = net + 1 + size / 4; end = bcast - 1; }
        var s = IpUtil.ToUInt32(server);
        if (s >= start && s <= end) { start = s + 1 <= end ? s + 1 : start; }

        PoolStart = IpUtil.ToAddress(start).ToString();
        PoolEnd = IpUtil.ToAddress(end).ToString();
        if (string.IsNullOrWhiteSpace(Router) || !IpUtil.TryParse(Router, out var r) || !IpUtil.SameSubnet(r, server, mask))
            Router = ServerAddress;
        if (string.IsNullOrWhiteSpace(Dns1)) { Dns1 = "8.8.8.8"; Dns2 = "1.1.1.1"; }
    }

    /// <summary>Raised after this view model changed an adapter, so the adapter list can be reloaded.</summary>
    public event EventHandler? AdaptersModified;

    /// <summary>Gives the selected adapter the server address as a static IP (the usual first step).</summary>
    [RelayCommand]
    private Task ConfigureAdapterAsync() => ConfigureAdapterCoreAsync();

    private async Task<bool> ConfigureAdapterCoreAsync()
    {
        if (SelectedAdapter is not { } adapter || !OperatingSystem.IsWindows()) return false;
        var profile = new IpProfile { Address = ServerAddress.Trim(), SubnetMask = SubnetMask.Trim(), DnsFromDhcp = false };
        var errors = profile.Validate();
        if (errors.Count > 0) { SetStatus(string.Join("\n", errors), true); return false; }
        var previous = adapter.ToProfile();
        try
        {
            await AdapterService.ApplyAsync(adapter.InterfaceIndex, profile);
            _log.Add(L.T("Adaptador \"{0}\" → IP fija {1} / {2}", adapter.Name, profile.Address, profile.SubnetMask));
            // Remember the original settings (not an intermediate IpDash one) to put them back on stop.
            if (_settings.PendingRestore?.AdapterId != adapter.Id)
                _settings.PendingRestore = new AdapterRestore { AdapterId = adapter.Id, AdapterName = adapter.Name, Previous = previous };
            _settings.PendingRestore.ServerAddress = profile.Address;
            try { _saveSettings(); } catch (Exception ex) { Debug.WriteLine(ex); }
            await Task.Delay(1000);
            AdaptersModified?.Invoke(this, EventArgs.Empty);
            SetStatus(L.T("\"{0}\" ahora tiene la IP fija {1}. Ya podés iniciar el servidor.", adapter.Name, profile.Address), Wpf.Ui.Controls.InfoBarSeverity.Success);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(L.T("No se pudo configurar el adaptador: {0}", ex.Message), true);
            return false;
        }
    }

    /// <summary>Waits until Windows has the address ready on the adapter (it takes a moment after netsh).</summary>
    private static async Task<bool> WaitForAddressAsync(string adapterId, string address)
    {
        for (var i = 0; i < 20; i++)
        {
            var nic = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == adapterId);
            if (nic?.GetIPProperties().UnicastAddresses.Any(u => u.Address.ToString() == address
                    && (!OperatingSystem.IsWindows() || u.DuplicateAddressDetectionState == System.Net.NetworkInformation.DuplicateAddressDetectionState.Preferred)) == true)
                return true;
            await Task.Delay(500);
        }
        return false;
    }

    [RelayCommand]
    private void AddReservation() => Reservations.Add(new ReservationRow());

    public void AddReservation(string mac, string ip, string name)
    {
        if (Reservations.Any(r => DhcpPacket.TryNormalizeMac(r.Mac, out var m) && m == mac)) return;
        Reservations.Add(new ReservationRow { Mac = mac, Ip = ip, Name = name });
        SaveConfig(BuildConfig());
    }

    [RelayCommand]
    private void RemoveReservation(ReservationRow? row)
    {
        if (row is not null) Reservations.Remove(row);
    }

    [RelayCommand(CanExecute = nameof(IsStopped))]
    private async Task StartAsync()
    {
        if (IsBasic) ApplyBasicDefaults();
        var config = BuildConfig();
        var errors = config.Validate();
        if (SelectedAdapter is null) errors.Insert(0, L.T("Elegí el adaptador de red donde servir DHCP."));
        if (errors.Count > 0) { SetStatus(string.Join("\n", errors), true); return; }

        // The adapter needs the server IP. Offer to set it instead of sending the user to another page.
        var adapter = SelectedAdapter!;
        if (!adapter.Addresses.Any(a => a.Address == config.ServerAddress))
        {
            var change = await Views.Dialogs.ConfirmAsync(L.T("Poner IP fija"),
                L.T("Para servir DHCP, \"{0}\" necesita la IP fija {1} / {2}. ¿La configuro ahora?\n\nDespués podés volver a DHCP desde Adaptadores.", adapter.Name, config.ServerAddress, config.SubnetMask),
                L.T("Poner IP e iniciar"));
            if (!change) return;
            if (!await ConfigureAdapterCoreAsync()) return;
            if (!await WaitForAddressAsync(adapter.Id, config.ServerAddress))
            {
                SetStatus(L.T("Windows todavía no activó la IP {0} en \"{1}\". Probá iniciar de nuevo en unos segundos.", config.ServerAddress, adapter.Name), true);
                return;
            }
        }

        SaveConfig(config);
        try
        {
            if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe)
            {
                if (await WindowsFirewall.EnsureDhcpRuleAsync(exe))
                    _log.Add(L.T("Se creó la regla del Firewall de Windows para UDP 67."));
            }
        }
        catch (Exception ex)
        {
            _log.Add(L.T("Aviso: {0}", ex.Message));
        }

        try
        {
            var server = new DhcpServer(config, _leases);
            server.Log += _log.Add;
            server.Start();
            _server = server;
            IsRunning = true;
            SelectedTab = 1;
            SetStatus(L.T("Sirviendo DHCP en \"{0}\" ({1} – {2}).", adapter.Name, config.PoolStart, config.PoolEnd), Wpf.Ui.Controls.InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, true);
            _log.Add(L.T("No se pudo iniciar: {0}", ex.Message));
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    public async Task StopAsync()
    {
        if (_server is null) return;
        await _server.StopAsync();
        _server = null;
        IsRunning = false;
        SetStatus("");
        if (RestoreAdapterOnStop) await RestoreAdapterAsync();
    }

    /// <summary>Whether stopping the server puts back the adapter settings it replaced.</summary>
    public bool RestoreAdapterOnStop
    {
        get => _settings.RestoreAdapterOnStop;
        set
        {
            if (_settings.RestoreAdapterOnStop == value) return;
            _settings.RestoreAdapterOnStop = value;
            if (!value) _settings.PendingRestore = null;
            try { _saveSettings(); } catch (Exception ex) { Debug.WriteLine(ex); }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Puts back the adapter settings IpDash replaced when it started the server (for example "automatic (DHCP)").
    /// Also runs at start-up in case IpDash was closed without stopping the server.
    /// </summary>
    public async Task RestoreAdapterAsync()
    {
        if (_settings.PendingRestore is not { } pending || IsRunning || !OperatingSystem.IsWindows()) return;
        _settings.PendingRestore = null;
        try { _saveSettings(); } catch (Exception ex) { Debug.WriteLine(ex); }

        var adapter = AdapterService.GetAdapters().FirstOrDefault(a => a.Id == pending.AdapterId);
        // Only if nobody changed the adapter since: it must still have the address IpDash gave it.
        if (adapter is null || !adapter.Addresses.Any(a => a.Address == pending.ServerAddress)) return;
        var previous = pending.Previous;
        if (!previous.UseDhcp && previous.Validate().Count > 0)
        {
            _log.Add(L.T("No se restauró \"{0}\": su configuración anterior no estaba completa.", adapter.Name));
            return;
        }
        try
        {
            await AdapterService.ApplyAsync(adapter.InterfaceIndex, previous);
            var what = previous.UseDhcp ? L.T("automática (DHCP)") : L.T("IP fija {0}", previous.Address);
            _log.Add(L.T("Adaptador \"{0}\" → vuelve a su configuración anterior: {1}", adapter.Name, what));
            SetStatus(L.T("\"{0}\" volvió a su configuración anterior: {1}.", adapter.Name, what), Wpf.Ui.Controls.InfoBarSeverity.Success);
            await Task.Delay(1000);
            AdaptersModified?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            SetStatus(L.T("No se pudo restaurar \"{0}\": {1}", adapter.Name, ex.Message), true);
        }
    }

    private static readonly HashSet<string> ConfigFields =
    [
        nameof(ServerAddress), nameof(PoolStart), nameof(PoolEnd), nameof(SubnetMask), nameof(Router),
        nameof(Dns1), nameof(Dns2), nameof(LeaseHours),
    ];

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && ConfigFields.Contains(name))
            ValidationText = string.Join("\n", BuildConfig().Validate());
        if (e.PropertyName is nameof(SubnetMask) or nameof(Router) or nameof(Dns1) or nameof(Dns2))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(NetworkSummary)));
            // A mistake in a folded section must not stay hidden.
            if (HasNetworkError) ShowNetworkOptions = true;
        }
    }

    /// <summary>Whether the "mask, gateway and DNS" section is unfolded.</summary>
    [ObservableProperty] private bool _showNetworkOptions;

    private bool HasNetworkError =>
        (SubnetMask.Length > 0 && (!IpUtil.TryParse(SubnetMask, out var m) || !IpUtil.IsValidMask(m)))
        || new[] { Router, Dns1, Dns2 }.Any(v => v.Trim().Length > 0 && !IpUtil.TryParse(v.Trim(), out _));

    /// <summary>One line describing the folded network settings, so they can be checked without opening them.</summary>
    public string NetworkSummary
    {
        get
        {
            var parts = new List<string>();
            if (SubnetMask.Trim().Length > 0) parts.Add(L.T("máscara {0}", SubnetMask.Trim()));
            parts.Add(Router.Trim().Length > 0 ? L.T("gateway {0}", Router.Trim()) : L.T("sin gateway"));
            var dns = string.Join(", ", new[] { Dns1, Dns2 }.Select(d => d.Trim()).Where(d => d.Length > 0));
            parts.Add(dns.Length > 0 ? L.T("DNS {0}", dns) : L.T("sin DNS"));
            return string.Join(" · ", parts);
        }
    }

    public string ReservationsSummary =>
        Reservations.Count == 0 ? L.T("Ninguna. Siempre la misma IP para un equipo, según su MAC.") : L.T("{0} reserva(s)", Reservations.Count);

    public string? PoolSizeText =>
        IpUtil.TryParse(PoolStart, out var a) && IpUtil.TryParse(PoolEnd, out var b) && IpUtil.ToUInt32(b) >= IpUtil.ToUInt32(a)
            ? L.T("{0} direcciones disponibles", IpUtil.ToUInt32(b) - IpUtil.ToUInt32(a) + 1)
            : null;

    partial void OnPoolStartChanged(string value) => OnPropertyChanged(nameof(PoolSizeText));
    partial void OnPoolEndChanged(string value) => OnPropertyChanged(nameof(PoolSizeText));

    private DhcpServerConfig BuildConfig() => new()
    {
        InterfaceId = SelectedAdapter?.Id ?? "",
        ServerAddress = ServerAddress.Trim(),
        PoolStart = PoolStart.Trim(),
        PoolEnd = PoolEnd.Trim(),
        SubnetMask = SubnetMask.Trim(),
        Router = Router.Trim(),
        DnsServers = new[] { Dns1, Dns2 }.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList(),
        DomainName = DomainName.Trim(),
        LeaseTimeSeconds = ParseHours(LeaseHours),
        PingBeforeOffer = PingBeforeOffer,
        Reservations = Reservations
            .Where(r => !string.IsNullOrWhiteSpace(r.Mac) || !string.IsNullOrWhiteSpace(r.Ip))
            .Select(r => new DhcpReservation
            {
                Mac = DhcpPacket.TryNormalizeMac(r.Mac, out var m) ? m : r.Mac.Trim(),
                Ip = r.Ip.Trim(),
                Name = r.Name.Trim(),
            }).ToList(),
    };

    private void LoadFromConfig(DhcpServerConfig c)
    {
        ServerAddress = c.ServerAddress;
        PoolStart = c.PoolStart;
        PoolEnd = c.PoolEnd;
        SubnetMask = c.SubnetMask;
        Router = c.Router;
        Dns1 = c.DnsServers.ElementAtOrDefault(0) ?? "";
        Dns2 = c.DnsServers.ElementAtOrDefault(1) ?? "";
        DomainName = c.DomainName;
        LeaseHours = (c.LeaseTimeSeconds / 3600.0).ToString("0.##", CultureInfo.CurrentCulture);
        PingBeforeOffer = c.PingBeforeOffer;
        Reservations.Clear();
        foreach (var r in c.Reservations) Reservations.Add(new ReservationRow { Mac = r.Mac, Ip = r.Ip, Name = r.Name });
    }

    private void SaveConfig(DhcpServerConfig config)
    {
        _settings.Dhcp = config;
        try { _saveSettings(); }
        catch (Exception ex) { Debug.WriteLine(ex); }
    }

    private static int ParseHours(string text)
    {
        text = text.Trim().Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && h > 0
            ? (int)Math.Round(h * 3600)
            : 0;
    }

    private void SetStatus(string text, bool error = false) =>
        SetStatus(text, error ? Wpf.Ui.Controls.InfoBarSeverity.Error : Wpf.Ui.Controls.InfoBarSeverity.Informational);

    private void SetStatus(string text, Wpf.Ui.Controls.InfoBarSeverity severity)
    {
        StatusSeverity = severity;
        Status = text;
    }
}

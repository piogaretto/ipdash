using IpDash.Core.Localization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpDash.Core.Net;
using IpDash.Core.Scan;
using Wpf.Ui.Controls;

namespace IpDash.App.ViewModels;

/// <summary>One row of the scan table; updates in place when name or ports arrive.</summary>
public partial class ScanRow : ObservableObject
{
    public required string Ip { get; init; }
    public uint SortKey { get; init; }
    [ObservableProperty] private string _hostName = "";
    [ObservableProperty] private string _mac = "";
    [ObservableProperty] private string _vendor = "";
    [ObservableProperty] private string _latency = "";
    [ObservableProperty] private string _ports = "";
    [ObservableProperty] private string _tag = "";
    public bool HasHttp { get; set; }
    public bool HasRdp { get; set; }
}

public partial class ScannerViewModel : ObservableObject
{
    private readonly OuiDatabase _oui;
    private readonly DhcpViewModel _dhcp;
    private readonly LogViewModel _log;
    private readonly Dictionary<string, ScanRow> _byIp = [];
    private CancellationTokenSource? _cts;
    private IReadOnlyList<AdapterInfo> _adapters = [];

    public ObservableCollection<ScanRow> Results { get; } = [];
    public ObservableCollection<AdapterInfo> Adapters { get; } = [];

    [ObservableProperty] private AdapterInfo? _selectedAdapter;
    [ObservableProperty] private string _range = "";
    [ObservableProperty] private bool _scanPorts;
    [ObservableProperty] private bool _resolveNames = true;
    [ObservableProperty] private ScanRow? _selectedRow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(CancelCommand))]
    private bool _isScanning;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _summary = L.T("Elegí un adaptador o escribí un rango y tocá Escanear.");
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private InfoBarSeverity _statusSeverity;
    [ObservableProperty] private bool _vendorsMissing;

    public bool IsIdle => !IsScanning;

    public bool HasStatus
    {
        get => Status.Length > 0;
        set { if (!value) Status = ""; }
    }

    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public ScannerViewModel(string dataFolder, DhcpViewModel dhcp, LogViewModel log)
    {
        _oui = new OuiDatabase(Path.Combine(dataFolder, "oui.csv"));
        _dhcp = dhcp;
        _log = log;
        VendorsMissing = !_oui.IsLoaded;
    }

    public void UpdateAdapters(IReadOnlyList<AdapterInfo> adapters)
    {
        _adapters = adapters;
        var selectedId = SelectedAdapter?.Id;
        Adapters.Clear();
        foreach (var a in adapters.Where(a => a.IsUp && a.Addresses.Any(x => !x.Address.StartsWith("169.254.", StringComparison.Ordinal))))
            Adapters.Add(a);
        SelectedAdapter = Adapters.FirstOrDefault(a => a.Id == selectedId) ?? Adapters.FirstOrDefault();
    }

    partial void OnSelectedAdapterChanged(AdapterInfo? value)
    {
        if (value is not null) Range = NetworkScanner.SuggestRange(value.PrimaryAddress, value.PrimaryMask);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ScanAsync()
    {
        if (!NetworkScanner.TryParseRange(Range, out var first, out var last, out var error))
        {
            SetStatus(error, InfoBarSeverity.Error);
            return;
        }

        Results.Clear();
        _byIp.Clear();
        SetStatus("", InfoBarSeverity.Informational);
        IsScanning = true;
        Progress = 0;
        var total = (int)(last - first + 1);
        var sw = Stopwatch.StartNew();
        _cts = new CancellationTokenSource();

        var options = new ScanOptions
        {
            ResolveNames = ResolveNames,
            ScanPorts = ScanPorts,
            LocalAddresses = _adapters.SelectMany(a => a.Addresses.Select(x => x.Address)).ToHashSet(),
            Gateways = _adapters.SelectMany(a => a.Gateways).ToHashSet(),
            LocalSubnets = _adapters.Where(a => a.IsUp)
                .SelectMany(a => a.Addresses)
                .Select(x => (IpUtil.Parse(x.Address), IpUtil.Parse(x.SubnetMask)))
                .ToList(),
        };
        var dispatcher = Application.Current.Dispatcher;
        var progress = new Progress<int>(n =>
        {
            Progress = 100.0 * n / total;
            Summary = L.T("Revisadas {0} de {1} direcciones · {2} equipos encontrados", n, total, Results.Count);
        });

        try
        {
            await new NetworkScanner(_oui).ScanAsync(first, last, options,
                r => dispatcher.BeginInvoke(() => Upsert(r)), progress, _cts.Token);
            Summary = L.T("{0} equipos encontrados en {1} direcciones ({2:0.0} s)", Results.Count, total, sw.Elapsed.TotalSeconds);
            _log.Add(L.T("Escaneo {0}: {1} equipos.", Range, Results.Count));
        }
        catch (OperationCanceledException)
        {
            Summary = L.T("Escaneo cancelado · {0} equipos encontrados", Results.Count);
        }
        finally
        {
            IsScanning = false;
            Progress = 100;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void Cancel() => _cts?.Cancel();

    private void Upsert(ScanResult r)
    {
        if (!_byIp.TryGetValue(r.Ip, out var row))
        {
            row = new ScanRow { Ip = r.Ip, SortKey = r.SortKey };
            _byIp[r.Ip] = row;
            // Keep the table ordered by IP as results arrive out of order.
            var index = 0;
            while (index < Results.Count && Results[index].SortKey < r.SortKey) index++;
            Results.Insert(index, row);
        }
        row.HostName = r.HostName;
        row.Mac = r.Mac;
        row.Vendor = r.Vendor;
        row.Latency = r.LatencyMs is { } ms ? (ms < 1 ? "<1 ms" : $"{ms} ms") : L.T("sin ping");
        lock (r.OpenPorts)
        {
            row.Ports = r.OpenPortsText;
            row.HasHttp = r.OpenPorts.Any(p => p is 80 or 443 or 8080);
            row.HasRdp = r.OpenPorts.Contains(3389);
        }
        row.Tag = r.IsThisComputer ? L.T("Esta PC") : r.IsGateway ? L.T("Gateway") : "";
    }

    [RelayCommand]
    private async Task DownloadVendorsAsync()
    {
        try
        {
            SetStatus(L.T("Descargando la lista de fabricantes del IEEE…"), InfoBarSeverity.Informational);
            using var handler = new SocketsHttpHandler { MaxAutomaticRedirections = 3, UseCookies = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("IpDash");
            await _oui.DownloadAsync(http);
            VendorsMissing = false;
            foreach (var row in Results.Where(r => r.Mac.Length > 0)) row.Vendor = _oui.Lookup(row.Mac);
            SetStatus(L.T("Lista de fabricantes lista ({0:N0} entradas).", _oui.Count), InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus(L.T("No se pudo descargar la lista: {0}", ex.Message), InfoBarSeverity.Error);
        }
    }

    [RelayCommand]
    private void CopyIp() { if (SelectedRow is not null) Clipboard.SetText(SelectedRow.Ip); }

    [RelayCommand]
    private void CopyMac() { if (SelectedRow is { Mac.Length: > 0 }) Clipboard.SetText(SelectedRow.Mac); }

    [RelayCommand]
    private void OpenWeb()
    {
        // Only a validated IPv4 address is ever passed to the shell.
        if (SelectedRow is null || !IpUtil.TryParse(SelectedRow.Ip, out var ip)) return;
        Process.Start(new ProcessStartInfo($"http://{ip}/") { UseShellExecute = true });
    }

    [RelayCommand]
    private void RemoteDesktop()
    {
        if (SelectedRow is null || !IpUtil.TryParse(SelectedRow.Ip, out var ip)) return;
        var psi = new ProcessStartInfo(ProcessRunner.SystemTool("mstsc.exe")) { UseShellExecute = false };
        psi.ArgumentList.Add($"/v:{ip}");
        Process.Start(psi);
    }

    [RelayCommand]
    private void Reserve()
    {
        if (SelectedRow is not { Mac.Length: > 0 } row) return;
        _dhcp.AddReservation(row.Mac, row.Ip, row.HostName);
        SetStatus(L.T("Reserva DHCP creada: {0} para {1}. Se aplica al reiniciar el servidor.", row.Ip, row.Mac), InfoBarSeverity.Success);
    }

    [RelayCommand]
    private void ExportCsv()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"escaneo-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            Filter = "CSV (*.csv)|*.csv",
        };
        if (dialog.ShowDialog() != true) return;
        var sb = new StringBuilder("IP,Nombre,MAC,Fabricante,Latencia,Puertos,Nota\r\n");
        foreach (var r in Results)
            sb.Append(string.Join(",", new[] { r.Ip, r.HostName, r.Mac, r.Vendor, r.Latency, r.Ports, r.Tag }
                .Select(TextSafety.CsvField))).Append("\r\n");
        File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        SetStatus(L.T("Exportado a {0}", dialog.FileName), InfoBarSeverity.Success);
    }

    private void SetStatus(string text, InfoBarSeverity severity)
    {
        StatusSeverity = severity;
        Status = text;
    }
}

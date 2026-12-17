using System.Collections.ObjectModel;
using System.Net;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpDash.Core.Diagnostics;
using IpDash.Core.Localization;
using IpDash.Core.Net;

namespace IpDash.App.ViewModels;

public enum DiagnosticTool { Ping, Traceroute, Dns, Ports }

public partial class DiagnosticsViewModel : ObservableObject
{
    private const int MaxLines = 5000;
    private CancellationTokenSource? _cts;

    public ObservableCollection<string> Output { get; } = [];
    public IReadOnlyList<DnsType> DnsTypes { get; } = Enum.GetValues<DnsType>();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPing), nameof(IsTraceroute), nameof(IsDns), nameof(IsPorts), nameof(HostPlaceholder))]
    private DiagnosticTool _tool = DiagnosticTool.Ping;

    [ObservableProperty] private string _host = "8.8.8.8";
    [ObservableProperty] private string _pingCount = "4";
    [ObservableProperty] private string _maxHops = "30";
    [ObservableProperty] private bool _resolveHopNames = true;
    [ObservableProperty] private DnsType _dnsType = DnsType.A;
    [ObservableProperty] private string _dnsServer = "";
    [ObservableProperty] private string _ports = "22,53,80,443,445,3389,8080";
    [ObservableProperty] private string _error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))]
    private bool _isRunning;

    public bool IsIdle => !IsRunning;
    public bool IsPing { get => Tool == DiagnosticTool.Ping; set { if (value) Tool = DiagnosticTool.Ping; } }
    public bool IsTraceroute { get => Tool == DiagnosticTool.Traceroute; set { if (value) Tool = DiagnosticTool.Traceroute; } }
    public bool IsDns { get => Tool == DiagnosticTool.Dns; set { if (value) Tool = DiagnosticTool.Dns; } }
    public bool IsPorts { get => Tool == DiagnosticTool.Ports; set { if (value) Tool = DiagnosticTool.Ports; } }

    public string HostPlaceholder => Tool == DiagnosticTool.Dns ? L.T("Nombre o IP (ej. google.com)") : L.T("IP o nombre (ej. 192.168.1.1)");
    public string SystemDnsHint => L.T("Vacío = DNS del sistema ({0})", DnsClient.SystemDnsServer()?.ToString() ?? "—");

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task RunAsync()
    {
        Error = "";
        if (!HostInput.IsValid(Host, out var hostError)) { Error = hostError; return; }

        // Validate the options of the selected tool before starting.
        var count = 4;
        var hops = 30;
        List<int> ports = [];
        IPAddress? dnsServer = null;
        switch (Tool)
        {
            case DiagnosticTool.Ping when !int.TryParse(PingCount, out count) || count is < 1 or > 1000:
                Error = L.T("La cantidad de pings va de 1 a 1000."); return;
            case DiagnosticTool.Traceroute when !int.TryParse(MaxHops, out hops) || hops is < 1 or > 64:
                Error = L.T("Los saltos van de 1 a 64."); return;
            case DiagnosticTool.Ports when !HostInput.TryParsePorts(Ports, out ports, out var portError):
                Error = portError; return;
            case DiagnosticTool.Dns:
                if (!string.IsNullOrWhiteSpace(DnsServer))
                {
                    if (!IPAddress.TryParse(DnsServer.Trim(), out dnsServer) || !(IpUtil.TryParse(DnsServer, out _) || dnsServer.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6))
                    { Error = L.T("El servidor DNS debe ser una IP."); return; }
                }
                else dnsServer = DnsClient.SystemDnsServer();
                if (dnsServer is null) { Error = L.T("No hay un servidor DNS configurado; escribí uno (ej. 1.1.1.1)."); return; }
                break;
        }

        Output.Clear();
        IsRunning = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var dispatcher = Application.Current.Dispatcher;
        void Write(string line) => dispatcher.BeginInvoke(() =>
        {
            Output.Add(line);
            if (Output.Count > MaxLines) Output.RemoveAt(0);
        });

        try
        {
            var host = Host.Trim();
            switch (Tool)
            {
                case DiagnosticTool.Ping:
                    await NetworkTools.PingAsync(host, count, Write, ct);
                    break;
                case DiagnosticTool.Traceroute:
                    await NetworkTools.TracerouteAsync(host, hops, ResolveHopNames, Write, ct);
                    break;
                case DiagnosticTool.Ports:
                    await NetworkTools.TestPortsAsync(host, ports, 1500, Write, ct);
                    break;
                case DiagnosticTool.Dns:
                    var answer = await DnsClient.QueryAsync(host, DnsType, dnsServer!, ct);
                    Write(L.T("Servidor {0} · {1} · {2} ms", answer.Server, answer.ResponseText, answer.Ms));
                    Write("");
                    if (answer.Records.Count == 0) Write(L.T("Sin registros {0} para {1}.", DnsType, host));
                    foreach (var r in answer.Records)
                        Write($"{r.Name,-32} {r.Ttl,7}  {r.Type,-6} {r.Data}");
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            Write(L.T("Detenido."));
        }
        catch (Exception ex)
        {
            Write(L.T("Error: {0}", ex.Message));
        }
        finally
        {
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _cts?.Cancel();

    [RelayCommand]
    private void Copy()
    {
        if (Output.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, Output));
    }
}

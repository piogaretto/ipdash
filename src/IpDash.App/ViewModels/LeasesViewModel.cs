using IpDash.Core.Localization;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpDash.Core.Dhcp;

namespace IpDash.App.ViewModels;

public sealed class LeaseRow
{
    public required Lease Lease { get; init; }
    public string Ip => Lease.Ip;
    public string Mac => Lease.Mac;
    public string HostName => Lease.HostName;
    public string Reserved => Lease.IsReservation ? L.T("Sí") : "";
    public required string StateText { get; init; }
    public required string ExpiresText { get; init; }
    public bool IsActive { get; init; }
    /// <summary>Language-independent state for styling: Bound, Offered, Declined or Inactive.</summary>
    public string StateKey => IsActive ? Lease.State.ToString() : "Inactive";
}

public partial class LeasesViewModel : ObservableObject
{
    private readonly LeaseStore _store;
    private readonly DhcpViewModel _dhcp;
    private readonly DispatcherTimer _timer;

    public ObservableCollection<LeaseRow> Leases { get; } = [];

    [ObservableProperty] private LeaseRow? _selectedLease;
    [ObservableProperty] private bool _showInactive;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private int _activeCount;

    public LeasesViewModel(LeaseStore store, DhcpViewModel dhcp)
    {
        _store = store;
        _dhcp = dhcp;
        _store.Changed += (_, _) => Application.Current?.Dispatcher.BeginInvoke(Refresh);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    partial void OnShowInactiveChanged(bool value) => Refresh();

    [RelayCommand]
    public void Refresh()
    {
        var now = DateTimeOffset.Now;
        var selectedIp = SelectedLease?.Ip;
        var all = _store.Snapshot();
        Leases.Clear();
        foreach (var l in all)
        {
            var active = l.IsActive(now);
            if (!active && !ShowInactive) continue;
            Leases.Add(new LeaseRow
            {
                Lease = l,
                IsActive = active,
                StateText = !active ? (l.State == LeaseState.Released ? L.T("Liberado") : L.T("Vencido")) : l.State switch
                {
                    LeaseState.Bound => L.T("Activo"),
                    LeaseState.Offered => L.T("Ofrecido"),
                    LeaseState.Declined => L.T("En conflicto"),
                    _ => l.State.ToString(),
                },
                ExpiresText = active ? L.T("en {0} ({1:g})", Remaining(l.Expires - now), l.Expires.LocalDateTime) : l.Expires.LocalDateTime.ToString("g"),
            });
        }
        SelectedLease = Leases.FirstOrDefault(r => r.Ip == selectedIp);
        var bound = all.Count(l => l.State == LeaseState.Bound && l.IsActive(now));
        ActiveCount = bound;
        Summary = L.T("{0} activo(s), {1} registro(s) en total", bound, all.Count);
    }

    [RelayCommand]
    private void Delete()
    {
        if (SelectedLease is not null) _store.Remove(SelectedLease.Ip);
    }

    [RelayCommand]
    private async Task ClearAllAsync()
    {
        if (await Views.Dialogs.ConfirmAsync(L.T("Vaciar leases"),
                L.T("¿Borrar todos los leases? Los clientes los volverán a pedir al renovar."), L.T("Borrar todo"), danger: true))
            _store.Clear();
    }

    /// <summary>Short confirmation shown above the table after an action.</summary>
    [ObservableProperty] private string _notice = "";
    [ObservableProperty] private bool _hasNotice;

    [RelayCommand]
    private void Reserve()
    {
        if (SelectedLease is not { } row || string.IsNullOrEmpty(row.Mac)) return;
        _dhcp.AddReservation(row.Mac, row.Ip, row.HostName);
        HasNotice = false;
        Notice = L.T("Se reservó {0} para {1}.\nSe aplica la próxima vez que inicies el servidor.", row.Ip, row.Mac);
        HasNotice = true;
    }

    [RelayCommand]
    private void CopyMac()
    {
        if (SelectedLease is not null) Clipboard.SetText(SelectedLease.Mac);
    }

    private static string Remaining(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} d {t.Hours} h"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min"
        : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min"
        : $"{Math.Max(0, (int)t.TotalSeconds)} s";
}

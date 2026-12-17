using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpDash.Core.Net;
using IpDash.Core.Settings;

namespace IpDash.App.ViewModels;

public partial class AdaptersViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;

    public ObservableCollection<AdapterInfo> Adapters { get; } = [];
    public ObservableCollection<IpProfile> Profiles { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedSummary))] private AdapterInfo? _selectedAdapter;
    [ObservableProperty] private IpProfile? _selectedProfile;

    // Editor
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(UseStatic))] private bool _useDhcp;
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _subnetMask = "255.255.255.0";
    [ObservableProperty] private string _gateway = "";
    [ObservableProperty] private string _dns1 = "";
    [ObservableProperty] private string _dns2 = "";
    [ObservableProperty] private bool _dnsFromDhcp = true;
    [ObservableProperty] private string _newProfileName = "";

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasStatus))] private Wpf.Ui.Controls.InfoBarSeverity _statusSeverity;
    [ObservableProperty] private string _validationText = "";

    public bool HasStatus
    {
        get => Status.Length > 0;
        set { if (!value) Status = ""; }
    }

    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    public bool UseStatic
    {
        get => !UseDhcp;
        set => UseDhcp = !value;
    }

    public event EventHandler? AdaptersChanged;

    public AdaptersViewModel(AppSettings settings, Action saveSettings, LogViewModel log)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        foreach (var p in settings.Profiles) Profiles.Add(p);
        Refresh();
    }

    [RelayCommand]
    public void Refresh()
    {
        var selectedId = SelectedAdapter?.Id;
        Adapters.Clear();
        foreach (var a in AdapterService.GetAdapters()) Adapters.Add(a);
        SelectedAdapter = Adapters.FirstOrDefault(a => a.Id == selectedId) ?? Adapters.FirstOrDefault();
        AdaptersChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedAdapterChanged(AdapterInfo? value)
    {
        if (value is not null) LoadEditor(value.ToProfile());
        SetStatus("");
    }

    partial void OnSelectedProfileChanged(IpProfile? value)
    {
        if (value is not null) NewProfileName = value.Name;
    }

    [RelayCommand]
    private void LoadProfile()
    {
        if (SelectedProfile is null) return;
        LoadEditor(SelectedProfile);
        SetStatus($"Perfil \"{SelectedProfile.Name}\" cargado. Revisalo y tocá Aplicar.");
    }

    [RelayCommand]
    private void SaveProfile()
    {
        var name = NewProfileName.Trim();
        if (name.Length == 0) { SetStatus("Escribí un nombre para el perfil.", true); return; }
        var profile = EditorProfile();
        profile.Name = name;
        var errors = profile.Validate();
        if (errors.Count > 0) { SetStatus(string.Join("\n", errors), true); return; }

        var existing = Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (existing is not null) Profiles[Profiles.IndexOf(existing)] = profile;
        else Profiles.Add(profile);
        SelectedProfile = profile;
        PersistProfiles();
        SetStatus($"Perfil \"{name}\" guardado.", Wpf.Ui.Controls.InfoBarSeverity.Success);
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        if (SelectedProfile is null) return;
        var name = SelectedProfile.Name;
        Profiles.Remove(SelectedProfile);
        PersistProfiles();
        SetStatus($"Perfil \"{name}\" eliminado.");
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (SelectedAdapter is null) return;
        var adapter = SelectedAdapter;
        var profile = EditorProfile();
        var errors = profile.Validate();
        if (errors.Count > 0) { SetStatus(string.Join("\n", errors), true); return; }

        IsBusy = true;
        SetStatus("Aplicando…");
        try
        {
            await AdapterService.ApplyAsync(adapter.InterfaceIndex, profile);
            var summary = profile.UseDhcp
                ? "DHCP"
                : $"{profile.Address} / {profile.SubnetMask}, gw {(string.IsNullOrWhiteSpace(profile.Gateway) ? "ninguno" : profile.Gateway)}";
            _log.Add($"Adaptador \"{adapter.Name}\" → {summary}");
            // Windows takes a moment to report the new address (longer when waiting for a DHCP lease).
            await Task.Delay(profile.UseDhcp ? 3000 : 1000);
            Refresh();
            SetStatus($"Listo: \"{adapter.Name}\" ahora usa {summary}.", Wpf.Ui.Controls.InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus($"No se pudo aplicar: {ex.Message}", true);
            _log.Add($"Error al configurar \"{adapter.Name}\": {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static readonly HashSet<string> EditorFields =
        [nameof(UseDhcp), nameof(Address), nameof(SubnetMask), nameof(Gateway), nameof(Dns1), nameof(Dns2), nameof(DnsFromDhcp)];

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && EditorFields.Contains(name))
            ValidationText = string.Join("\n", EditorProfile().Validate());
    }

    public string SelectedSummary => SelectedAdapter is not { } a ? ""
        : string.Join("   ·   ", new[]
        {
            a.Addresses.Count > 0 ? string.Join(", ", a.Addresses) : "sin IP",
            a.Gateways.Count > 0 ? $"gw {string.Join(", ", a.Gateways)}" : "sin gateway",
            a.DnsServers.Count > 0 ? $"DNS {string.Join(", ", a.DnsServers)}" : "sin DNS",
            a.Mac.Length > 0 ? a.Mac : "",
        }.Where(x => x.Length > 0));

    private void LoadEditor(IpProfile p)
    {
        UseDhcp = p.UseDhcp;
        Address = p.Address;
        SubnetMask = p.SubnetMask;
        Gateway = p.Gateway;
        Dns1 = p.DnsServers.ElementAtOrDefault(0) ?? "";
        Dns2 = p.DnsServers.ElementAtOrDefault(1) ?? "";
        DnsFromDhcp = p.DnsFromDhcp;
    }

    private IpProfile EditorProfile() => new()
    {
        UseDhcp = UseDhcp,
        Address = Address.Trim(),
        SubnetMask = SubnetMask.Trim(),
        Gateway = Gateway.Trim(),
        DnsServers = new[] { Dns1, Dns2 }.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList(),
        DnsFromDhcp = UseDhcp && DnsFromDhcp,
    };

    private void PersistProfiles()
    {
        _settings.Profiles = [.. Profiles];
        _saveSettings();
    }

    private void SetStatus(string text, bool error = false) =>
        SetStatus(text, error ? Wpf.Ui.Controls.InfoBarSeverity.Error : Wpf.Ui.Controls.InfoBarSeverity.Informational);

    private void SetStatus(string text, Wpf.Ui.Controls.InfoBarSeverity severity)
    {
        StatusSeverity = severity;
        Status = text;
    }
}

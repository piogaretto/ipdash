using IpDash.Core.Localization;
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
        SetStatus(L.T("Perfil \"{0}\" cargado. Revisalo y tocá Aplicar.", SelectedProfile.Name));
    }

    [RelayCommand]
    private void SaveProfile()
    {
        var name = NewProfileName.Trim();
        if (name.Length == 0) { SetStatus(L.T("Escribí un nombre para el perfil."), true); return; }
        var profile = EditorProfile();
        profile.Name = name;
        // A DHCP profile keeps the DNS choice; a static one never takes DNS from DHCP.
        var errors = profile.Validate();
        if (errors.Count > 0) { SetStatus(string.Join("\n", errors), true); return; }

        var existing = Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (existing is not null) Profiles[Profiles.IndexOf(existing)] = profile;
        else Profiles.Add(profile);
        SelectedProfile = profile;
        PersistProfiles();
        SetStatus(L.T("Perfil \"{0}\" guardado.", name), Wpf.Ui.Controls.InfoBarSeverity.Success);
    }

    [RelayCommand]
    private async Task DeleteProfileAsync(IpProfile? profile)
    {
        profile ??= SelectedProfile;
        if (profile is null) return;
        if (!await Views.Dialogs.ConfirmAsync(L.T("Eliminar perfil"), L.T("¿Eliminar el perfil \"{0}\"?", profile.Name), L.T("Eliminar"), danger: true))
            return;
        Profiles.Remove(profile);
        PersistProfiles();
        SetStatus(L.T("Perfil \"{0}\" eliminado.", profile.Name));
    }

    /// <summary>Applies what is in the editor.</summary>
    [RelayCommand]
    private Task ApplyAsync() => SelectedAdapter is { } a ? ApplyProfileAsync(a, EditorProfile()) : Task.CompletedTask;

    /// <summary>One click: applies a saved profile straight to the selected adapter.</summary>
    [RelayCommand]
    private async Task QuickApplyAsync(IpProfile? profile)
    {
        if (profile is null || SelectedAdapter is not { } a) return;
        LoadEditor(profile);
        await ApplyProfileAsync(a, profile.Clone(), profile.Name);
    }

    [RelayCommand]
    private async Task SwitchToDhcpAsync()
    {
        if (SelectedAdapter is not { } a) return;
        var dhcp = new IpProfile { UseDhcp = true, DnsFromDhcp = true };
        LoadEditor(dhcp);
        await ApplyProfileAsync(a, dhcp);
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (_undo is not { } undo) return;
        var adapter = Adapters.FirstOrDefault(x => x.Id == undo.AdapterId);
        if (adapter is null) { SetStatus(L.T("El adaptador ya no está disponible."), true); return; }
        SelectedAdapter = adapter;
        LoadEditor(undo.Profile);
        await ApplyProfileAsync(adapter, undo.Profile, L.T("configuración anterior"), recordUndo: false);
        _undo = null;
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Used by the tray menu: applies a profile (or DHCP when null) and returns the outcome.</summary>
    public async Task<(bool Ok, string Message)> ApplyFromTrayAsync(AdapterInfo adapter, IpProfile? profile)
    {
        var target = profile?.Clone() ?? new IpProfile { UseDhcp = true, DnsFromDhcp = true };
        SelectedAdapter = Adapters.FirstOrDefault(a => a.Id == adapter.Id) ?? adapter;
        LoadEditor(target);
        await ApplyProfileAsync(adapter, target, profile?.Name);
        return (StatusSeverity == Wpf.Ui.Controls.InfoBarSeverity.Success, Status);
    }

    private (string AdapterId, IpProfile Profile)? _undo;
    public bool CanUndo => _undo is not null && !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }

    private async Task ApplyProfileAsync(AdapterInfo adapter, IpProfile profile, string? label = null, bool recordUndo = true)
    {
        var errors = profile.Validate();
        if (errors.Count > 0) { SetStatus(string.Join("\n", errors), true); return; }

        if (!profile.UseDhcp && IpUtil.TryParse(profile.Address, out var ip)
            && adapter.Addresses.All(x => x.Address != ip.ToString()))
        {
            SetStatus(L.T("Verificando que {0} esté libre…", ip));
            IsBusy = true;
            var inUse = await IpConflictDetector.IsInUseAsync(ip);
            IsBusy = false;
            if (inUse && !await Views.Dialogs.ConfirmAsync(L.T("Posible conflicto de IP"),
                    L.T("Otro equipo ya responde en {0}. Si la usás puede haber un conflicto de IP.\n\n¿Aplicar de todas formas?", ip),
                    L.T("Aplicar igual"), danger: true))
            {
                SetStatus(L.T("Cancelado: {0} está en uso en la red.", ip), Wpf.Ui.Controls.InfoBarSeverity.Warning);
                return;
            }
        }

        var previous = adapter.ToProfile();
        IsBusy = true;
        SetStatus(L.T("Aplicando…"));
        try
        {
            await AdapterService.ApplyAsync(adapter.InterfaceIndex, profile);
            var summary = profile.UseDhcp
                ? L.T("DHCP")
                : L.T("{0} / {1}, gw {2}", profile.Address, profile.SubnetMask, string.IsNullOrWhiteSpace(profile.Gateway) ? L.T("ninguno") : profile.Gateway);
            if (label is not null) summary = $"{label} ({summary})";
            _log.Add(L.T("Adaptador \"{0}\" → {1}", adapter.Name, summary));
            if (recordUndo) _undo = (adapter.Id, previous);
            // Windows takes a moment to report the new address (longer when waiting for a DHCP lease).
            await Task.Delay(profile.UseDhcp ? 3000 : 1000);
            Refresh();
            SetStatus(L.T("Listo: \"{0}\" ahora usa {1}.", adapter.Name, summary), Wpf.Ui.Controls.InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            SetStatus(L.T("No se pudo aplicar: {0}", ex.Message), true);
            _log.Add(L.T("Error al configurar \"{0}\": {1}", adapter.Name, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Fills mask and gateway while the user types the IP, until they edit the gateway themselves.
    private bool _gatewayAuto;
    private bool _fillingGateway;

    partial void OnAddressChanged(string value)
    {
        if (_loadingEditor || !IpUtil.TryParse(value, out var ip)) return;
        if (!IpUtil.TryParse(SubnetMask, out var mask) || !IpUtil.IsValidMask(mask))
        {
            SubnetMask = "255.255.255.0";
            mask = IpUtil.Parse(SubnetMask);
        }
        if (string.IsNullOrWhiteSpace(Gateway) || _gatewayAuto)
        {
            _fillingGateway = true;
            Gateway = IpConflictDetector.SuggestGateway(ip, mask)?.ToString() ?? "";
            _fillingGateway = false;
            _gatewayAuto = true;
        }
    }

    partial void OnGatewayChanged(string value)
    {
        if (!_fillingGateway) _gatewayAuto = false;
    }

    private static readonly HashSet<string> EditorFields =
        [nameof(UseDhcp), nameof(Address), nameof(SubnetMask), nameof(Gateway), nameof(Dns1), nameof(Dns2), nameof(DnsFromDhcp)];

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && EditorFields.Contains(name))
            ValidationText = string.Join("\n", EditorProfile().Validate());
        if (e.PropertyName is nameof(Dns1) or nameof(Dns2) or nameof(DnsFromDhcp) or nameof(UseDhcp))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(DnsChoice)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowCustomDns)));
        }
    }

    /// <summary>Well-known public DNS services offered as one-click choices.</summary>
    private static readonly (string Key, string Primary, string Secondary)[] DnsPresets =
    [
        ("cloudflare", "1.1.1.1", "1.0.0.1"),
        ("google", "8.8.8.8", "8.8.4.4"),
        ("quad9", "9.9.9.9", "149.112.112.112"),
    ];

    // Set when the user picks "Personalizado" so the choice doesn't jump back to a preset that happens to match.
    private bool _customDns;

    /// <summary>The DNS choice as one value: auto, cloudflare, google, quad9 or custom.</summary>
    public string DnsChoice
    {
        get
        {
            if (UseDhcp && DnsFromDhcp) return "auto";
            if (_customDns) return "custom";
            var preset = DnsPresets.FirstOrDefault(p => p.Primary == Dns1.Trim() && p.Secondary == Dns2.Trim());
            return preset.Key ?? "custom";
        }
        set
        {
            if (value == DnsChoice && value != "custom") return;
            _customDns = value == "custom";
            switch (value)
            {
                case "auto":
                    // Only DHCP can hand out DNS servers; a fixed IP needs them written down.
                    if (!UseDhcp) return;
                    DnsFromDhcp = true;
                    break;
                case "custom":
                    DnsFromDhcp = false;
                    break;
                default:
                    var preset = DnsPresets.FirstOrDefault(p => p.Key == value);
                    if (preset.Key is null) return;
                    DnsFromDhcp = false;
                    Dns1 = preset.Primary;
                    Dns2 = preset.Secondary;
                    break;
            }
            OnPropertyChanged(nameof(DnsChoice));
            OnPropertyChanged(nameof(ShowCustomDns));
        }
    }

    /// <summary>The two DNS fields show only for a custom choice (or when a fixed IP has none yet).</summary>
    public bool ShowCustomDns => DnsChoice == "custom";

    public string SelectedSummary => SelectedAdapter is not { } a ? ""
        : string.Join("   ·   ", new[]
        {
            a.Addresses.Count > 0 ? string.Join(", ", a.Addresses) : L.T("sin IP"),
            a.Gateways.Count > 0 ? $"gw {string.Join(", ", a.Gateways)}" : L.T("sin gateway"),
            a.DnsServers.Count > 0 ? $"DNS {string.Join(", ", a.DnsServers)}" : L.T("sin DNS"),
            a.Mac.Length > 0 ? a.Mac : "",
        }.Where(x => x.Length > 0));

    private bool _loadingEditor;

    private void LoadEditor(IpProfile p)
    {
        _loadingEditor = true;
        _gatewayAuto = false;
        UseDhcp = p.UseDhcp;
        Address = p.Address;
        SubnetMask = p.SubnetMask;
        Gateway = p.Gateway;
        Dns1 = p.DnsServers.ElementAtOrDefault(0) ?? "";
        Dns2 = p.DnsServers.ElementAtOrDefault(1) ?? "";
        DnsFromDhcp = p.DnsFromDhcp;
        _customDns = false;
        _loadingEditor = false;
        OnPropertyChanged(nameof(DnsChoice));
        OnPropertyChanged(nameof(ShowCustomDns));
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

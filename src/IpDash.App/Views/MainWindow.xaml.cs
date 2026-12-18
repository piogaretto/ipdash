using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using IpDash.App.ViewModels;
using IpDash.Core.Localization;
using IpDash.Core.Net;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace IpDash.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private bool _exitRequested;
    private bool _shutdownDone;
    private bool _trayHintShown;
    private bool _loadingLanguage;

    public MainWindow()
    {
        _vm = new MainViewModel();
        DataContext = _vm;
        InitializeComponent();

        // Follow the Windows light/dark setting.
        SystemThemeWatcher.Watch(this);

        Navigation.SetPageProviderService(new PageProvider(_vm));
        Loaded += (_, _) =>
        {
            Navigation.Navigate(typeof(AdaptersPage));
            _loadingLanguage = true;
            LanguageBox.SelectedValue = _vm.Settings.Language is L.Spanish or L.English ? _vm.Settings.Language : "auto";
            _loadingLanguage = false;
        };

        // Narrow window: fold the menu to icons so the content keeps its room.
        SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 940;
            if (e.PreviousSize.Width == 0 || (e.PreviousSize.Width >= 940) != wide) Navigation.IsPaneOpen = wide;
        };

        // After an update the new exe is in place: close normally (stops the server, saves) and start it.
        _vm.Update.RestartRequested += exe =>
        {
            _exitRequested = true;
            _restartPath = exe;
            Close();
        };

        _vm.Adapters.AdaptersChanged += (_, _) => BuildTrayMenu();
        _vm.Adapters.Profiles.CollectionChanged += (_, _) => BuildTrayMenu();
        _vm.Dhcp.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DhcpViewModel.IsRunning)) BuildTrayMenu(); };
        BuildTrayMenu();
    }

    // ---- Tray ---------------------------------------------------------------------------------

    private AdapterInfo? TrayAdapter =>
        _vm.Adapters.Adapters.FirstOrDefault(a => a.Id == _vm.Settings.TrayAdapterId)
        ?? _vm.Adapters.SelectedAdapter
        ?? _vm.Adapters.Adapters.FirstOrDefault();

    private void BuildTrayMenu()
    {
        var adapter = TrayAdapter;
        var menu = new ContextMenu();

        menu.Items.Add(new MenuItem
        {
            Header = adapter is null ? L.T("Sin adaptadores") : $"{adapter.Name} · {(adapter.PrimaryAddress.Length > 0 ? adapter.PrimaryAddress : L.T("sin IP"))} ({adapter.ModeText})",
            IsEnabled = false,
        });

        var pick = new MenuItem { Header = L.T("Cambiar adaptador") };
        foreach (var a in _vm.Adapters.Adapters)
        {
            var item = new MenuItem { Header = $"{a.Name}  {a.PrimaryAddress}", IsCheckable = true, IsChecked = a.Id == adapter?.Id };
            item.Click += (_, _) =>
            {
                _vm.Settings.TrayAdapterId = a.Id;
                _vm.Save();
                BuildTrayMenu();
            };
            pick.Items.Add(item);
        }
        menu.Items.Add(pick);
        menu.Items.Add(new Separator());

        if (_vm.Adapters.Profiles.Count == 0)
            menu.Items.Add(new MenuItem { Header = L.T("Sin perfiles: creá uno en Adaptadores"), IsEnabled = false });
        foreach (var profile in _vm.Adapters.Profiles)
        {
            var item = new MenuItem { Header = profile.UseDhcp ? $"{profile.Name}  (DHCP)" : $"{profile.Name}  ({profile.Address})" };
            item.Click += async (_, _) => await ApplyFromTrayAsync(profile);
            menu.Items.Add(item);
        }
        var dhcp = new MenuItem { Header = L.T("Volver a DHCP") };
        dhcp.Click += async (_, _) => await ApplyFromTrayAsync(null);
        menu.Items.Add(dhcp);
        menu.Items.Add(new Separator());

        var server = new MenuItem { Header = _vm.Dhcp.IsRunning ? L.T("Detener servidor DHCP") : L.T("Iniciar servidor DHCP") };
        server.Click += async (_, _) =>
        {
            if (_vm.Dhcp.IsRunning) await _vm.Dhcp.StopCommand.ExecuteAsync(null);
            else await _vm.Dhcp.StartCommand.ExecuteAsync(null);
            if (!IsVisible)
                ToastWindow.Show(_vm.Dhcp.IsRunning ? _vm.Dhcp.StateText : (_vm.Dhcp.Status.Length > 0 ? _vm.Dhcp.Status : L.T("Servidor DHCP detenido.")), _vm.Dhcp.IsRunning || _vm.Dhcp.Status.Length == 0);
        };
        menu.Items.Add(server);
        menu.Items.Add(new Separator());

        var open = new MenuItem { Header = L.T("Abrir IpDash"), FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => ShowFromTray();
        menu.Items.Add(open);
        var exit = new MenuItem { Header = L.T("Salir") };
        exit.Click += (_, _) => { _exitRequested = true; Close(); };
        menu.Items.Add(exit);

        Tray.Menu = menu;
        Tray.TooltipText = adapter is null ? "IpDash" : $"IpDash · {adapter.Name} {adapter.PrimaryAddress}";
    }

    private async Task ApplyFromTrayAsync(IpDash.Core.Net.IpProfile? profile)
    {
        if (TrayAdapter is not { } adapter) return;
        var (ok, message) = await _vm.Adapters.ApplyFromTrayAsync(adapter, profile);
        if (message.Length > 0 && (!IsVisible || WindowState == WindowState.Minimized)) ToastWindow.Show(message, ok);
    }

    private void OnTrayLeftClick(object sender, RoutedEventArgs e) => ShowFromTray();

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ---- Language -----------------------------------------------------------------------------

    private async void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingLanguage || LanguageBox.SelectedValue is not string lang || lang == _vm.Settings.Language) return;
        _vm.Settings.Language = lang;
        _vm.Save();
        var restart = await Dialogs.ConfirmAsync(L.T("Idioma"), L.T("El idioma se aplica al reiniciar IpDash. ¿Reiniciar ahora?"), L.T("Reiniciar"));
        if (!restart || Environment.ProcessPath is not { } exe) return;
        _exitRequested = true;
        _restartPath = exe;
        Close();
    }

    private string? _restartPath;

    // ---- Closing ------------------------------------------------------------------------------

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!_exitRequested && _vm.Settings.KeepInTray)
        {
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                ToastWindow.Show(L.T("IpDash sigue en la bandeja. Clic derecho en el ícono para cambiar de perfil; \"Salir\" para cerrarla."));
            }
            return;
        }

        if (_shutdownDone) { base.OnClosing(e); return; }
        // Stop the server and save before exiting.
        e.Cancel = true;
        _shutdownDone = true;
        await _vm.ShutdownAsync();
        Tray.Dispose();
        if (_restartPath is not null)
        {
            // Already elevated, so the new instance starts elevated without another prompt.
            Process.Start(new ProcessStartInfo(_restartPath) { UseShellExecute = false });
        }
        Application.Current.Shutdown();
    }

    private static readonly Type[] ShortcutPages =
        [typeof(AdaptersPage), typeof(DhcpPage), typeof(ScannerPage), typeof(DiagnosticsPage), typeof(LogPage), typeof(SecurityPage)];

    /// <summary>Ctrl+1…6 jump to a section; F5 refreshes the adapters and leases.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is >= Key.D1 and <= Key.D6)
        {
            Navigation.Navigate(ShortcutPages[e.Key - Key.D1]);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F5)
        {
            _vm.Adapters.RefreshCommand.Execute(null);
            _vm.Leases.Refresh();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Creates each page once, bound to its view model.</summary>
    private sealed class PageProvider(MainViewModel vm) : INavigationViewPageProvider
    {
        private readonly Dictionary<Type, object> _pages = [];

        public object? GetPage(Type pageType)
        {
            if (_pages.TryGetValue(pageType, out var page)) return page;
            object? dataContext = pageType.Name switch
            {
                nameof(AdaptersPage) => vm.Adapters,
                nameof(DhcpPage) => vm.Dhcp,
                nameof(ScannerPage) => vm.Scanner,
                nameof(DiagnosticsPage) => vm.Diagnostics,
                nameof(LogPage) => vm.Log,
                nameof(SecurityPage) => vm,
                _ => null,
            };
            if (Activator.CreateInstance(pageType) is not FrameworkElement element) return null;
            element.DataContext = dataContext;
            _pages[pageType] = element;
            return element;
        }
    }
}

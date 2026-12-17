using System.ComponentModel;
using IpDash.App.ViewModels;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace IpDash.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private bool _closing;

    public MainWindow()
    {
        _vm = new MainViewModel();
        DataContext = _vm;
        InitializeComponent();

        // Follow the Windows light/dark setting.
        SystemThemeWatcher.Watch(this);

        Navigation.SetPageProviderService(new PageProvider(_vm));
        Loaded += (_, _) => Navigation.Navigate(typeof(AdaptersPage));
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_closing) { base.OnClosing(e); return; }
        // Stop the server cleanly before exiting.
        e.Cancel = true;
        _closing = true;
        await _vm.ShutdownAsync();
        Close();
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
                nameof(LeasesPage) => vm.Leases,
                nameof(LogPage) => vm.Log,
                nameof(ScannerPage) => vm.Scanner,
                nameof(SecurityPage) => vm,
                _ => null,
            };
            if (Activator.CreateInstance(pageType) is not System.Windows.FrameworkElement element) return null;
            element.DataContext = dataContext;
            _pages[pageType] = element;
            return element;
        }
    }
}

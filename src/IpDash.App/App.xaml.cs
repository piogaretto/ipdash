using IpDash.Core.Localization;
using System.Windows;
using System.Windows.Threading;

namespace IpDash.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        Views.WheelScroll.Register();
        base.OnStartup(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "IpDash", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

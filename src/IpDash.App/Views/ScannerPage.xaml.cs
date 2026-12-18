using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace IpDash.App.Views;

public partial class ScannerPage : Page
{
    public ScannerPage() => InitializeComponent();

    // "Más" opens its menu on a normal click, under the button.
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu: { } menu } button) return;
        menu.DataContext = button.DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}

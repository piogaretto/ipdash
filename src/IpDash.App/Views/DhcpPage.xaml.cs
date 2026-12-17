using System.Windows.Controls;

namespace IpDash.App.Views;

public partial class DhcpPage : Page
{
    public DhcpPage() => InitializeComponent();

    // Fade the new tab in instead of switching abruptly.
    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, Tabs) || Tabs.SelectedItem is not TabItem { Content: System.Windows.UIElement content }) return;
        Motion.FadeIn(content);
    }
}

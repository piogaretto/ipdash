using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using IpDash.App.ViewModels;

namespace IpDash.App.Views;

public partial class SecurityPage : Page
{
    public const string RepoUrl = "https://github.com/piogaretto/ipdash";

    public SecurityPage() => InitializeComponent();

    private static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private void OpenRepo(object sender, RoutedEventArgs e) => Open(RepoUrl);

    private void OpenSecurityPolicy(object sender, RoutedEventArgs e) => Open(RepoUrl + "/security/policy");

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !Directory.Exists(vm.DataFolder)) return;
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        {
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(vm.DataFolder);
        Process.Start(psi);
    }
}

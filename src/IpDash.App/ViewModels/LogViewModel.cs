using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace IpDash.App.ViewModels;

public partial class LogViewModel : ObservableObject
{
    private const int MaxEntries = 2000;

    public ObservableCollection<string> Entries { get; } = [];

    /// <summary>Safe to call from any thread.</summary>
    public void Add(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss}  {message}";
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Append(line);
        else dispatcher.BeginInvoke(() => Append(line));
    }

    private void Append(string line)
    {
        Entries.Insert(0, line);
        while (Entries.Count > MaxEntries) Entries.RemoveAt(Entries.Count - 1);
    }

    [RelayCommand]
    private void Clear() => Entries.Clear();

    [RelayCommand]
    private void Copy() => Clipboard.SetText(string.Join(Environment.NewLine, Entries.Reverse()));
}

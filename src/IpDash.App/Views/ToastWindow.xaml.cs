using System.Windows;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace IpDash.App.Views;

/// <summary>Small notification near the clock, for actions run from the tray while the window is hidden.</summary>
public partial class ToastWindow : Window
{
    private static ToastWindow? _current;

    private ToastWindow(string message, bool ok)
    {
        InitializeComponent();
        MessageText.Text = message;
        StatusIcon.Symbol = ok ? SymbolRegular.CheckmarkCircle24 : SymbolRegular.ErrorCircle24;
        StatusIcon.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush");
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 8;
            Top = area.Bottom - ActualHeight - 8;
            Motion.FadeIn(Root, offsetY: 12, milliseconds: 220);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(ok ? 4 : 8) };
        timer.Tick += (_, _) => { timer.Stop(); Dismiss(); };
        timer.Start();
        MouseLeftButtonUp += (_, _) => Dismiss();
    }

    private bool _closing;

    private void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        Motion.FadeOut(Root, Close);
    }

    public static void Show(string message, bool ok = true)
    {
        _current?.Close();
        _current = new ToastWindow(message, ok);
        _current.Closed += (s, _) => { if (ReferenceEquals(_current, s)) _current = null; };
        _current.Show();
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IpDash.Core.Localization;
using IpDash.Core.Net;

namespace IpDash.App.Views;

/// <summary>
/// Marks a text box as an IPv4 field: while the user types something that is not a valid address, the border turns
/// red and a tooltip says why, before anything is applied (error prevention). Empty stays neutral.
/// Usage: views:IpField.Kind="Address" or "Mask".
/// </summary>
public static class IpField
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(string), typeof(IpField), new PropertyMetadata(null, OnKindChanged));

    public static string? GetKind(DependencyObject d) => (string?)d.GetValue(KindProperty);
    public static void SetKind(DependencyObject d, string? value) => d.SetValue(KindProperty, value);

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        box.TextChanged -= OnTextChanged;
        if (e.NewValue is not null)
        {
            box.TextChanged += OnTextChanged;
            Check(box);
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e) => Check((TextBox)sender);

    private static void Check(TextBox box)
    {
        var text = box.Text.Trim();
        string? error = null;
        if (text.Length > 0)
        {
            if (!IpUtil.TryParse(text, out var ip)) error = L.T("No es una IP válida. Ejemplo: 192.168.1.10");
            else if (GetKind(box) == "Mask" && !IpUtil.IsValidMask(ip)) error = L.T("No es una máscara válida. Ejemplo: 255.255.255.0");
        }

        if (error is null)
        {
            box.ClearValue(Control.BorderBrushProperty);
            box.ClearValue(FrameworkElement.ToolTipProperty);
        }
        else
        {
            box.SetResourceReference(Control.BorderBrushProperty, "SystemFillColorCriticalBrush");
            box.ToolTip = error;
        }
    }
}

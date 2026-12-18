using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace IpDash.App.Views;

/// <summary>
/// Mouse-wheel scrolling everywhere: scrolls the innermost list or page under the pointer that can still move in
/// that direction, and passes the wheel on to the page when a table or list reaches its end (instead of the wheel
/// getting stuck on inner controls).
/// </summary>
public static class WheelScroll
{
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is not DependencyObject source) return;

        var up = e.Delta > 0;
        for (var node = source; node is not null; node = Parent(node))
        {
            // An open drop-down or an editable value handles its own wheel.
            if (node is ComboBox { IsDropDownOpen: true } or Slider) return;
            if (node is not ScrollViewer sv || sv.ScrollableHeight <= 0) continue;
            var canMove = up ? sv.VerticalOffset > 0 : sv.VerticalOffset < sv.ScrollableHeight;
            if (!canMove) continue;

            var lines = Math.Max(1, Math.Abs(e.Delta) / Mouse.MouseWheelDeltaForOneLine) * SystemParameters.WheelScrollLines;
            if (lines <= 0) lines = 3;
            for (var i = 0; i < lines; i++)
            {
                if (up) sv.LineUp();
                else sv.LineDown();
            }
            e.Handled = true;
            return;
        }
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);
}

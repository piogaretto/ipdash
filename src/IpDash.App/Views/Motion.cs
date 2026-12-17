using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace IpDash.App.Views;

/// <summary>Short Fluent-style transitions. Respects the Windows "show animations" setting.</summary>
public static class Motion
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    /// <summary>Fades and lifts an element into place.</summary>
    public static void FadeIn(UIElement element, double offsetY = 8, int milliseconds = 200)
    {
        if (!Enabled) return;
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = Ease });
        var move = new TranslateTransform(0, offsetY);
        element.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offsetY, 0, duration) { EasingFunction = Ease });
    }

    /// <summary>Fades an element out, then runs <paramref name="done"/>.</summary>
    public static void FadeOut(UIElement element, Action done, int milliseconds = 150)
    {
        if (!Enabled) { done(); return; }
        var fade = new DoubleAnimation(element.Opacity, 0, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease };
        fade.Completed += (_, _) => done();
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}

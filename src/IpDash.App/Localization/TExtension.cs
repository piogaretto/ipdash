using System.Windows.Markup;
using IpDash.Core.Localization;

namespace IpDash.App.Localization;

/// <summary>XAML: Text="{l:T 'Texto en español'}" shows the text in the app's language.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    public string Text { get; set; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}

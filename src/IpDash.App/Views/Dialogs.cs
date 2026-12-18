using System.Windows;
using System.Windows.Controls;
using IpDash.Core.Localization;
using Wpf.Ui.Controls;

namespace IpDash.App.Views;

/// <summary>Fluent-styled dialogs, instead of the classic Windows message box.</summary>
public static class Dialogs
{
    /// <summary>Asks before an action; the button says what will happen ("Borrar", "Aplicar"), never just "Sí".</summary>
    public static async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
    {
        var box = Create(title, message);
        box.PrimaryButtonText = confirmText;
        box.PrimaryButtonAppearance = danger ? ControlAppearance.Danger : ControlAppearance.Primary;
        box.CloseButtonText = L.T("Cancelar");
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    /// <summary>A message with a single "Aceptar" button.</summary>
    public static async Task InfoAsync(string title, string message)
    {
        var box = Create(title, message);
        box.IsPrimaryButtonEnabled = false;
        box.PrimaryButtonText = "";
        box.CloseButtonText = L.T("Aceptar");
        await box.ShowDialogAsync();
    }

    private static Wpf.Ui.Controls.MessageBox Create(string title, string message)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            IsSecondaryButtonEnabled = false,
            SecondaryButtonText = "",
            MinWidth = 380,
        };
        if (Application.Current?.MainWindow is { IsVisible: true } owner) box.Owner = owner;
        return box;
    }
}

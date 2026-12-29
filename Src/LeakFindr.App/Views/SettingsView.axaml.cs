using Avalonia.Controls;
using Avalonia.Interactivity;
using LeakFindr.App.ViewModels;

namespace LeakFindr.App.Views;

internal sealed partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    // A text box holds a string, which cannot be zeroed. Its text is taken as characters, which Setup.Save zeroes, and
    // the boxes are emptied before anything else happens. The keys are never in a view model or a binding.
    private async void SaveKeysClicked(object? sender, RoutedEventArgs e)
    {
        char[] clientId = Take(ClientIdBox);
        char[] secret = Take(ApiSecretBox);
        if (DataContext is SettingsViewModel settings)
            await settings.SaveKeysAsync(clientId, secret);
    }

    private static char[] Take(TextBox box)
    {
        char[] typed = (box.Text ?? "").ToCharArray();
        box.Clear();
        return typed;
    }
}

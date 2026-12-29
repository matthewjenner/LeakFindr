using Avalonia.Controls;
using LeakFindr.App.ViewModels;

namespace LeakFindr.App.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Storing a new connection takes a moment. Closing during it could waste one of the trial's ten.
        if (DataContext is MainWindowViewModel { Desk.MustFinish: true })
            e.Cancel = true;
        base.OnClosing(e);
    }
}

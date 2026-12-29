using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using LeakFindr.App.ViewModels;
using LeakFindr.App.Views;
using LeakFindr.Platform;

namespace LeakFindr.App;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var model = new MainWindowViewModel(AppServicesFactory.Open, new FilePicker(window));
            window.DataContext = model;
            // Windows writes the message of a crash to its event log, unredacted. So an error is shown instead.
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                model.Desk.ShowProblem(e.Exception);
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

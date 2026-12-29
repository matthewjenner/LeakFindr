using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace LeakFindr.Mail.App;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var model = new MailViewModel(
                Sandbox.IsOn, desktop.Args?.FirstOrDefault(), MailSettingsStore.ForMail(), MailFolder.Read, () => DateOnly.FromDateTime(DateTime.Now));
            window.DataContext = model;
            // Windows writes the message of a crash to its event log, and it could quote the mail.
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                e.Handled = true;
                model.ShowProblem(e.Exception);
            };
            window.Opened += async (_, _) => await model.StartAsync();
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

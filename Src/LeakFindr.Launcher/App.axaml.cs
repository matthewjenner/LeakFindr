using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LeakFindr.Mail;

namespace LeakFindr.Launcher;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mail = new MailAccess(new MailSandbox("LeakFindr.Mail"), MailSettingsStore.ForLauncher(), MailSettingsStore.ForMail());
            var window = new MainWindow();
            window.DataContext = new LauncherViewModel(new InstalledPrograms(mail), mail, new FolderPicker(window));
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

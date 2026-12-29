using Avalonia.Controls;

namespace LeakFindr.Mail.App;

public sealed partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as MailViewModel)?.Stop();
        base.OnClosed(e);
    }
}

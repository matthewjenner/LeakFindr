using Avalonia;
using Avalonia.Headless;
using LeakFindr.App.Views;

namespace LeakFindr.App.Tests;

/// <summary>The real App on Avalonia's headless platform (Avalonia.Headless.XUnit fails discovery on xunit.v3 4).</summary>
public static class TestApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action test) => Session.Value.Dispatch(test, TestContext.Current.CancellationToken);
}

public sealed class MainWindowTests
{
    [Fact]
    public Task TheWindowOpens() => TestApp.Run(() =>
    {
        var window = new MainWindow();
        window.Show();
        window.IsVisible.Should().BeTrue();
        window.Title.Should().Be("LeakFindr");
        window.Close();
    });
}

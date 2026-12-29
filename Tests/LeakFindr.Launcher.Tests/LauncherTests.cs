using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace LeakFindr.Launcher.Tests;

public sealed class LauncherTests
{
    [Fact]
    public async Task TheSecondStartsOnlyAfterTheFirstHasEnded()
    {
        var programs = new FakePrograms();
        var launcher = new LauncherViewModel(programs);
        Task bank = launcher.OpenBankCommand.ExecuteAsync(null);
        launcher.IsFree.Should().BeFalse();
        await launcher.OpenMailCommand.ExecuteAsync(null);
        programs.Started.Should().Equal(LaunchedProgram.Bank);

        programs.End();
        await bank;
        launcher.IsFree.Should().BeTrue();
        Task mail = launcher.OpenMailCommand.ExecuteAsync(null);
        programs.Started.Should().Equal(LaunchedProgram.Bank, LaunchedProgram.Mail);
        programs.End();
        await mail;
    }

    [Fact]
    public async Task OneThatWasStartedSomeOtherWayCountsToo()
    {
        var programs = new FakePrograms { AnyIsOpen = true };
        var launcher = new LauncherViewModel(programs);
        await launcher.OpenMailCommand.ExecuteAsync(null);
        programs.Started.Should().BeEmpty();
        launcher.Status.Should().Be("One of them is still open. Close it first.");
    }

    [Fact]
    public async Task AProgramThatDoesNotStartIsExplained()
    {
        var programs = new FakePrograms();
        var launcher = new LauncherViewModel(programs);
        Task mail = launcher.OpenMailCommand.ExecuteAsync(null);
        programs.End(started: false);
        await mail;
        (launcher.Status, launcher.IsFree).Should().Be(("Could not start the mail program.", true));
    }

    [Fact]
    public void BothProgramsAreBuiltNextToItAndShareNothing()
    {
        // The launcher's own output folder: that of the tests does not get the copies.
        string configuration = typeof(LauncherTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        string output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..",
            "Src/LeakFindr.Launcher/bin", configuration, Path.GetFileName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))));
        foreach (LaunchedProgram program in Enum.GetValues<LaunchedProgram>())
        {
            string path = Path.Combine(output, Path.GetRelativePath(AppContext.BaseDirectory, InstalledPrograms.PathOf(program)));
            File.Exists(path).Should().BeTrue(path);
            File.Exists(Path.ChangeExtension(path, ".dll")).Should().BeTrue();
        }
        Names("LeakFindr").Should().Contain("LeakFindr.Core.dll").And.NotContain(n => n.StartsWith("LeakFindr.Mail") || n.StartsWith("LeakFindrMail"));
        Names("LeakFindrMail").Should().Contain("LeakFindr.Mail.dll").And.NotContain("LeakFindr.Core.dll").And.NotContain("LeakFindr.Platform.dll");

        string[] Names(string folder) => [.. Directory.GetFiles(Path.Combine(output, folder)).Select(f => Path.GetFileName(f))];
    }

    [Fact]
    public Task TheWindowShowsTwoButtonsAndLocksThemWhileOneRuns() => TestApp.Run(() =>
    {
        var programs = new FakePrograms();
        var launcher = new LauncherViewModel(programs);
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Button[] buttons = [.. window.GetVisualDescendants().OfType<Button>().Where(b => b.Name is "BankButton" or "MailButton")];
        buttons.Should().HaveCount(2).And.OnlyContain(b => b.IsEffectivelyEnabled);
        if (Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS") is { Length: > 0 } folder)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using WriteableBitmap frame = window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(folder, "launcher.png"), PngBitmapEncoderOptions.Default);
        }
        launcher.OpenBankCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        buttons.Should().OnlyContain(b => !b.IsEffectivelyEnabled);
        programs.End();
        window.Close();
    });
}

/// <summary>The real App on Avalonia's headless platform (Avalonia.Headless.XUnit fails discovery on xunit.v3 4).</summary>
public static class TestApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action test) => Session.Value.Dispatch(test, TestContext.Current.CancellationToken);
}

internal sealed class FakePrograms : IPrograms
{
    private TaskCompletionSource<bool> _running = new();

    public List<LaunchedProgram> Started { get; } = [];

    public bool AnyIsOpen { get; set; }

    public Task<bool> RunAsync(LaunchedProgram program)
    {
        Started.Add(program);
        _running = new TaskCompletionSource<bool>();
        return _running.Task;
    }

    public void End(bool started = true) => _running.SetResult(started);
}

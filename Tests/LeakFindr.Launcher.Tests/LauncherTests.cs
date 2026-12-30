using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LeakFindr.Mail;

namespace LeakFindr.Launcher.Tests;

public sealed class LauncherTests
{
    [Fact]
    public async Task TheSecondStartsOnlyAfterTheFirstHasEnded()
    {
        var fakes = new Fakes { Folder = "Z:/saved" };
        LauncherViewModel launcher = fakes.Launcher();
        Task bank = launcher.OpenBankCommand.ExecuteAsync(null);
        launcher.IsFree.Should().BeFalse();
        await launcher.OpenMailCommand.ExecuteAsync(null);
        Until(() => launcher.Status == "Close the bank app to choose again.");
        fakes.Started.Should().Equal(LaunchedProgram.Bank);

        fakes.End();
        await bank;
        launcher.IsFree.Should().BeTrue();
        Task mail = launcher.OpenMailCommand.ExecuteAsync(null);
        Until(() => launcher.Status == "Close the mail program to choose again.");
        fakes.Started.Should().Equal(LaunchedProgram.Bank, LaunchedProgram.Mail);
        fakes.End();
        await mail;
    }

    [Fact]
    public async Task OneThatWasStartedSomeOtherWayCountsToo()
    {
        var fakes = new Fakes { Folder = "Z:/saved", AnyIsOpen = true };
        LauncherViewModel launcher = fakes.Launcher();
        await launcher.OpenMailCommand.ExecuteAsync(null);
        fakes.Started.Should().BeEmpty();
        launcher.Status.Should().Be("One of them is still open. Close it first.");
    }

    [Fact]
    public async Task AProgramThatDoesNotStartIsExplained()
    {
        var fakes = new Fakes { Folder = "Z:/saved", FailsToStart = "Windows could not start it." };
        LauncherViewModel launcher = fakes.Launcher();
        await launcher.OpenMailCommand.ExecuteAsync(null);
        (launcher.Status, launcher.IsFree, launcher.IsStarting).Should().Be(("Windows could not start it.", true, false));
    }

    /// <summary>Windows can take a moment over both. The window must not wait for it, and Mail must wait for the tick.</summary>
    [Fact]
    public async Task SlowWorkIsDoneAwayFromTheWindowAndInOrder()
    {
        using var windows = new ManualResetEventSlim();
        var fakes = new Fakes { Mailboxes = [new Mailbox("Z:/one.pst", false), new Mailbox("Z:/two.pst", false)], WaitsFor = windows };
        LauncherViewModel launcher = fakes.Launcher();
        launcher.Mailboxes[0].IsChosen = true;
        launcher.Mailboxes[1].IsChosen = true;
        Task mail = launcher.OpenMailCommand.ExecuteAsync(null);
        (launcher.IsStarting, launcher.IsFree).Should().Be((true, false));
        fakes.Started.Should().BeEmpty();

        windows.Set();
        Until(() => !launcher.IsStarting);
        fakes.Chosen.Should().Equal("Z:/one.pst", "Z:/two.pst");
        fakes.Started.Should().Equal(LaunchedProgram.Mail);
        launcher.IsFree.Should().BeFalse();
        fakes.End();
        await mail;
    }

    private static void Until(Func<bool> done) =>
        SpinWait.SpinUntil(done, TimeSpan.FromSeconds(10)).Should().BeTrue("it should not take this long");

    [Fact]
    public async Task TheFirstTimeMailAsksForTheFolder()
    {
        var fakes = new Fakes();
        LauncherViewModel launcher = fakes.Launcher();
        launcher.FolderText.Should().Be("None chosen yet");
        await launcher.OpenMailCommand.ExecuteAsync(null);
        fakes.Started.Should().BeEmpty("nothing was chosen");

        fakes.Picks = "Z:/saved";
        Task mail = launcher.OpenMailCommand.ExecuteAsync(null);
        Until(() => fakes.Started.Count > 0 && !launcher.IsStarting);
        fakes.Started.Should().Equal(LaunchedProgram.Mail);
        launcher.FolderText.Should().Be("Z:/saved");
        fakes.End();
        await mail;
        fakes.Asked.Should().Be(2);
        fakes.Launcher().FolderText.Should().Be("Z:/saved", "it is remembered");
    }

    [Fact]
    public async Task AFolderThatCannotBeUsedIsExplainedAndTheOldOneKept()
    {
        var fakes = new Fakes { Folder = "Z:/saved", Picks = "Z:/", Refuses = "That folder holds more." };
        LauncherViewModel launcher = fakes.Launcher();
        await launcher.ChooseFolderCommand.ExecuteAsync(null);
        (launcher.Status, launcher.FolderText).Should().Be(("That folder holds more.", "Z:/saved"));
    }

    [Fact]
    public async Task ATickedMailboxIsEnoughAndIsRemembered()
    {
        var fakes = new Fakes { Mailboxes = [new Mailbox("Z:/one.pst", false), new Mailbox("Z:/two.pst", false)] };
        LauncherViewModel launcher = fakes.Launcher();
        launcher.Mailboxes.Select(m => m.Name).Should().Equal("one", "two");
        fakes.Chosen.Should().BeNull("nothing was ticked yet");
        launcher.Mailboxes[1].IsChosen = true;
        Task mail = launcher.OpenMailCommand.ExecuteAsync(null);
        Until(() => !launcher.IsStarting);
        fakes.Chosen.Should().Equal("Z:/two.pst");
        fakes.Started.Should().Equal(LaunchedProgram.Mail);
        fakes.End();
        await mail;
        fakes.Asked.Should().Be(0, "no folder is needed");

        fakes.Refuses = "Windows said no.";
        launcher.Mailboxes[0].IsChosen = true;
        Until(() => launcher.Status == "Windows said no.");
    }

    [Fact]
    public void AllThreeProgramsHaveTheIcon()
    {
        string launcher = Path.Combine(Path.GetDirectoryName(BuiltPathOf(LaunchedProgram.Bank))!, "../LeakFindrLauncher.exe");
        // The largest picture in the icon, which a program holds as it is.
        byte[] icon = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "../../../../../Src/Shared/LeakFindr.ico"));
        ReadOnlySpan<byte> picture = icon.AsSpan(icon.AsSpan().IndexOf(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
        foreach (string program in new[] { launcher, BuiltPathOf(LaunchedProgram.Bank), BuiltPathOf(LaunchedProgram.Mail) })
            File.ReadAllBytes(program).AsSpan().IndexOf(picture).Should().BePositive(program);
    }

    [Fact]
    public void BothProgramsAreBuiltNextToItAndShareNothing()
    {
        foreach (LaunchedProgram program in Enum.GetValues<LaunchedProgram>())
        {
            File.Exists(BuiltPathOf(program)).Should().BeTrue();
            File.Exists(Path.ChangeExtension(BuiltPathOf(program), ".dll")).Should().BeTrue();
        }
        Names(LaunchedProgram.Bank).Should().Contain("LeakFindr.Core.dll").And.NotContain(n => n.StartsWith("LeakFindr.Mail") || n.StartsWith("LeakFindrMail"));
        Names(LaunchedProgram.Mail).Should().Contain("LeakFindr.Mail.dll").And.NotContain("LeakFindr.Core.dll").And.NotContain("LeakFindr.Platform.dll");

        static string[] Names(LaunchedProgram program) =>
            [.. Directory.GetFiles(Path.GetDirectoryName(BuiltPathOf(program))!).Select(f => Path.GetFileName(f))];
    }

    /// <summary>Where the launcher's own build puts a program: the output folder of the tests does not get the copies.</summary>
    internal static string BuiltPathOf(LaunchedProgram program)
    {
        string configuration = typeof(LauncherTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        string output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..",
            "Src/LeakFindr.Launcher/bin", configuration, Path.GetFileName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))));
        return Path.Combine(output, Path.GetRelativePath(AppContext.BaseDirectory, InstalledPrograms.PathOf(program)));
    }

    [Fact]
    public Task TheWindowLocksItsButtonsWhileAProgramRuns() => TestApp.Run(() =>
    {
        var fakes = new Fakes { Folder = "Z:/saved", Mailboxes = [new Mailbox("Z:/someone.pst", true), new Mailbox("Z:/other.pst", false)] };
        LauncherViewModel launcher = fakes.Launcher();
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.Icon.Should().NotBeNull();
        window.GetVisualDescendants().OfType<CheckBox>().Select(c => c.IsChecked).Should().Equal(true, false);
        Button[] buttons =
            [.. window.GetVisualDescendants().OfType<Button>().Where(b => b.Name is "BankButton" or "MailButton" or "ChooseFolderButton")];
        buttons.Should().HaveCount(3).And.OnlyContain(b => b.IsEffectivelyEnabled);
        if (Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS") is { Length: > 0 } folder)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using WriteableBitmap frame = window.CaptureRenderedFrame()!;
            frame.Save(Path.Combine(folder, "launcher.png"), PngBitmapEncoderOptions.Default);
        }
        Control spinner = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "Spinner");
        spinner.IsVisible.Should().BeFalse();
        using var windows = new ManualResetEventSlim();
        fakes.WaitsFor = windows;
        launcher.OpenBankCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        buttons.Should().OnlyContain(b => !b.IsEffectivelyEnabled);
        spinner.IsVisible.Should().BeTrue();
        windows.Set();
        Until(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return !spinner.IsVisible;
        });
        buttons.Should().OnlyContain(b => !b.IsEffectivelyEnabled);
        fakes.End();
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

/// <summary>Everything the launcher's window needs, made up.</summary>
internal sealed class Fakes : IPrograms, IMailAccess, IFolderPicker
{
    private TaskCompletionSource _running = new();

    public List<LaunchedProgram> Started { get; } = [];

    public bool AnyIsOpen { get; set; }

    public string? Folder { get; set; }

    public string? Picks { get; set; }

    public string? Refuses { get; set; }

    public int Asked { get; private set; }

    public LauncherViewModel Launcher() => new(this, this, this);

    public string? FailsToStart { get; set; }

    /// <summary>Holds up whatever Windows would do.</summary>
    public ManualResetEventSlim? WaitsFor { get; set; }

    public Task Start(LaunchedProgram program)
    {
        WaitsFor?.Wait(TimeSpan.FromSeconds(10));
        if (FailsToStart is not null)
            throw new MailFileException(FailsToStart);
        Started.Add(program);
        _running = new TaskCompletionSource();
        return _running.Task;
    }

    public IReadOnlyList<Mailbox> Mailboxes { get; set; } = [];

    public IReadOnlyList<string>? Chosen { get; private set; }

    public void Choose(IReadOnlyList<string> paths)
    {
        WaitsFor?.Wait(TimeSpan.FromSeconds(10));
        Chosen = Refuses is null ? paths : throw new MailFileException(Refuses);
    }

    public void Use(string folder) => Folder = Refuses is null ? folder : throw new MailFileException(Refuses);

    public Task<string?> PickAsync()
    {
        Asked++;
        return Task.FromResult(Picks);
    }

    public void End() => _running.SetResult();
}

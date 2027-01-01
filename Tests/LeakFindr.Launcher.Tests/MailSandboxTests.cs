using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using LeakFindr.Mail;

namespace LeakFindr.Launcher.Tests;

/// <summary>A real AppContainer around a script that tries what the mail program must not be able to do.</summary>
public sealed class MailSandboxTests : IDisposable
{
    // Started directly: Windows does not start a script by itself in a sandbox.
    private static readonly string CommandPrompt = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private readonly string _root = Directory.CreateTempSubdirectory("LeakFindr.Launcher.Tests").FullName;
    private readonly MailSandbox _sandbox = new("LeakFindr.Tests." + Guid.NewGuid().ToString("N"));
    private readonly MailSettingsStore _own;
    private readonly MailSettingsStore _settings;
    private readonly MailAccess _access;
    private readonly string _saved;

    public MailSandboxTests()
    {
        _own = new MailSettingsStore(Path.Combine(_root, "launcher", "settings.json"), _ => null);
        _settings = new MailSettingsStore(Path.Combine(_root, "settings", "settings.json"), _ => null);
        _access = new MailAccess(_sandbox, _own, _settings, Path.Combine(_root, "outlook"));
        _saved = Folder("saved", "a.txt");
    }

    [Fact]
    public async Task InTheSandboxOnlyTheFolderCanBeReadAndOnlyTheSettingsChanged()
    {
        _access.Use(_saved);
        // Moved in afterwards, so it did not get the folder's access by itself.
        string secret = Folder("secret", "b.txt");
        File.Move(Path.Combine(Folder("other", "late.txt"), "late.txt"), Path.Combine(_saved, "late.txt"));
        CutOff(Folder("other", "cut.txt"), "cut.txt");
        File.Move(Path.Combine(_root, "other", "cut.txt"), Path.Combine(_saved, "cut.txt"));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string script = Script(
            ("read", $"type \"{_saved}\\a.txt\""),
            ("late", $"type \"{_saved}\\late.txt\""),
            ("cut", $"type \"{_saved}\\cut.txt\""),
            ("change", $"echo x>\"{_saved}\\new.txt\""),
            ("changecut", $"echo x>>\"{_saved}\\cut.txt\""),
            ("secret", $"type \"{secret}\\b.txt\""),
            ("launcher", $"type \"{_own.Location}\\settings.json\""),
            ("settings", $"echo x>\"{_settings.Location}\\new.txt\""));
        string network = $"curl.exe -s -m 3 http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/ {Quietly}";
        File.AppendAllText(script, network + "\r\n");

        _access.Prepare(script).Should().Equal(_saved);
        using (Process boxed = _sandbox.Start(CommandPrompt, "/d", "/c", script))
            await boxed.WaitForExitAsync(TestContext.Current.CancellationToken);
        Results().Should().Equal("read", "late", "cut", "settings");
        listener.Pending().Should().BeFalse("the sandbox has no network");

        // The same without the sandbox, or the above would prove nothing.
        using (Process free = Process.Start(new ProcessStartInfo(CommandPrompt, ["/d", "/c", script]) { UseShellExecute = false, CreateNoWindow = true })!)
            await free.WaitForExitAsync(TestContext.Current.CancellationToken);
        Results().Should().Equal("read", "late", "cut", "change", "changecut", "secret", "launcher", "settings");
        listener.Pending().Should().BeTrue();
    }

    [Fact]
    public async Task AFolderChosenBeforeCannotBeReadAnymore()
    {
        CutOff(_saved, "cut.txt");
        _access.Use(_saved);
        string next = Folder("next", "c.txt");
        _access.Use(next);
        // Opened directly: "type" would fail on the folder already, whatever the file allows.
        string script = Script(("before", $"findstr . <\"{_saved}\\a.txt\""), ("cut", $"findstr . <\"{_saved}\\cut.txt\""), ("now", $"type \"{next}\\c.txt\""));
        _access.Prepare(script).Should().Equal(next);
        using Process boxed = _sandbox.Start(CommandPrompt, "/d", "/c", script);
        await boxed.WaitForExitAsync(TestContext.Current.CancellationToken);
        Results().Should().Equal("now");
    }

    [Fact]
    public async Task OnlyTheTickedMailboxesCanBeReadAndNoneChanged()
    {
        string outlook = Folder("outlook", "one.ost");
        string one = Path.Combine(outlook, "one.ost"), two = Path.Combine(outlook, "two.ost"), other = Path.Combine(outlook, "notes.txt");
        File.WriteAllText(two, "made up");
        File.WriteAllText(other, "made up");
        _access.Use(_saved);
        _access.Mailboxes.Should().Equal(new Mailbox(one, false), new Mailbox(two, false));
        _access.Choose([one, two]);
        // Changed one's mind, and asked for a file that is no mailbox.
        _access.Choose([two, other, Path.Combine(_saved, "a.txt")]);
        _access.Mailboxes.Should().Equal(new Mailbox(one, false), new Mailbox(two, true));
        _access.Folder.Should().Be(_saved, "it is still remembered");

        // Opened directly: "type" would look into the folder first, which is not allowed.
        string script = Script(("one", $"findstr . <\"{one}\""), ("two", $"findstr . <\"{two}\""), ("change", $"echo x>>\"{two}\""),
            ("other", $"findstr . <\"{other}\""), ("list", $"dir \"{outlook}\""));
        _access.Prepare(script).Should().Equal(two);
        using (Process boxed = _sandbox.Start(CommandPrompt, "/d", "/c", script))
            await boxed.WaitForExitAsync(TestContext.Current.CancellationToken);
        Results().Should().Equal("two");
        File.ReadAllText(two).Should().Be("made up");
    }

    [Fact]
    public void TheMailProgramCannotPointTheLauncherAtAnotherFolder()
    {
        // From before there was a sandbox: taken over once.
        _settings.Save(new MailSettings(_saved, "old.me@example.org"));
        _access.Folder.Should().Be(_saved);
        _access.Use(_saved);
        _settings.Save(new MailSettings(Folder("secret", "b.txt")));
        _access.Folder.Should().Be(_saved);
        File.WriteAllText(Path.Combine(_own.Location, "settings.json"), "{ damaged");
        _access.Folder.Should().BeNull();
    }

    [Fact]
    public void FoldersThatHoldMoreThanMailAreRefused()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] wide =
        [
            Path.GetPathRoot(_root)!, profile, profile + "\\", Path.GetDirectoryName(profile)!, Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Path.Combine(_root, "missing"),
        ];
        foreach (string folder in wide)
            FluentActions.Invoking(() => _access.Use(folder)).Should().Throw<MailFileException>(folder);
        _own.Exists.Should().BeFalse();
    }

    [Fact]
    public void WhatCannotStartIsExplainedAndNeverStartedWithoutTheSandbox()
    {
        FluentActions.Invoking(() => _access.Start(Path.Combine(_root, "none.exe"))).Should().Throw<MailFileException>().WithMessage("Choose the folder*");
        _access.Use(_saved);
        FluentActions.Invoking(() => _access.Start(Path.Combine(_root, "none.exe"))).Should().Throw<MailFileException>().WithMessage("*sandbox*");
    }

    [Fact]
    public async Task TheRealMailProgramOpensItsWindowInTheSandbox()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is not null, "needs a desktop");
        _access.Use(_saved);
        string program = LauncherTests.BuiltPathOf(LaunchedProgram.Mail);
        try
        {
            using Process mail = _access.Start(program);
            try
            {
                long started = Stopwatch.GetTimestamp();
                while (mail.MainWindowTitle != "LeakFindr Mail" && !mail.HasExited && Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(20))
                {
                    await Task.Delay(100, TestContext.Current.CancellationToken);
                    mail.Refresh();
                }
                mail.HasExited.Should().BeFalse();
                mail.MainWindowTitle.Should().Be("LeakFindr Mail");
            }
            finally
            {
                mail.Kill();
                await mail.WaitForExitAsync(CancellationToken.None);
            }
        }
        finally
        {
            _sandbox.Withdraw(Path.GetDirectoryName(program)!);
        }
    }

    public void Dispose()
    {
        _sandbox.Remove();
        Directory.Delete(_root, recursive: true);
    }

    private string Folder(string name, string file)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        File.WriteAllText(Path.Combine(folder, file), "made up");
        return folder;
    }

    /// <summary>Makes a file that does not take its folder's rights. On GitHub's runner, a file that is moved becomes one.</summary>
    private static void CutOff(string folder, string name)
    {
        var file = new FileInfo(Path.Combine(folder, name));
        File.WriteAllText(file.FullName, "made up");
        FileSecurity access = file.GetAccessControl(AccessControlSections.Access);
        access.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        file.SetAccessControl(access);
    }

    /// <summary>Tries each command, and notes in the settings folder which of them worked.</summary>
    private string Script(params (string Name, string Command)[] attempts)
    {
        string script = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "program")).FullName, "try.cmd");
        File.WriteAllLines(script,
        [
            "@echo off",
            .. attempts.Select(a => $"({a.Command}) {Quietly} && echo {a.Name}>>\"{ResultFile}\""),
        ]);
        return script;
    }

    private string ResultFile => Path.Combine(_settings.Location, "result.txt");

    // Not to NUL: GitHub's runner does not let a sandbox open it, and a command whose output has nowhere to go is not run.
    private string Quietly => $">\"{Path.Combine(_settings.Location, "output.txt")}\" 2>&1";

    private string[] Results()
    {
        string[] lines = File.ReadAllLines(ResultFile);
        File.Delete(ResultFile);
        return lines;
    }
}

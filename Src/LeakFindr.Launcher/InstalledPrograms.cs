using System.ComponentModel;
using System.Diagnostics;
using LeakFindr.Mail;

namespace LeakFindr.Launcher;

internal enum LaunchedProgram
{
    Bank,
    Mail,
}

internal interface IPrograms
{
    /// <summary>Either program is running, whoever started it.</summary>
    bool AnyIsOpen { get; }

    /// <summary>Starts a program and waits until it has ended.</summary>
    /// <exception cref="MailFileException">It could not be started, and why.</exception>
    Task RunAsync(LaunchedProgram program);
}

/// <summary>The two programs, each in its own folder next to this one. The mail program only ever starts in its sandbox.</summary>
internal sealed class InstalledPrograms(MailAccess mail) : IPrograms
{
    public bool AnyIsOpen => Enum.GetValues<LaunchedProgram>().Any(p => IsOpen(NameOf(p)));

    public async Task RunAsync(LaunchedProgram program)
    {
        using Process started = program == LaunchedProgram.Mail ? mail.Start(PathOf(program)) : StartBank();
        await started.WaitForExitAsync();
    }

    internal static string PathOf(LaunchedProgram program) =>
        Path.Combine(AppContext.BaseDirectory, NameOf(program), NameOf(program) + ".exe");

    private static Process StartBank()
    {
        const string problem = "Could not start the bank app.";
        try
        {
            return Process.Start(new ProcessStartInfo(PathOf(LaunchedProgram.Bank)) { UseShellExecute = false }) ?? throw new MailFileException(problem);
        }
        catch (Win32Exception)
        {
            throw new MailFileException(problem);
        }
    }

    private static string NameOf(LaunchedProgram program) => program == LaunchedProgram.Bank ? "LeakFindr" : "LeakFindrMail";

    private static bool IsOpen(string name)
    {
        Process[] running = Process.GetProcessesByName(name);
        foreach (Process process in running)
            process.Dispose();
        return running.Length > 0;
    }
}

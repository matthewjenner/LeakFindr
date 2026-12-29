using System.ComponentModel;
using System.Diagnostics;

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
    /// <returns>Whether it could be started.</returns>
    Task<bool> RunAsync(LaunchedProgram program);
}

/// <summary>The two programs, each in its own folder next to this one. They are given nothing.</summary>
internal sealed class InstalledPrograms : IPrograms
{
    public bool AnyIsOpen => Enum.GetValues<LaunchedProgram>().Any(p => IsOpen(NameOf(p)));

    public async Task<bool> RunAsync(LaunchedProgram program)
    {
        try
        {
            using Process? started = Process.Start(new ProcessStartInfo(PathOf(program)) { UseShellExecute = false });
            if (started is null)
                return false;
            await started.WaitForExitAsync();
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    internal static string PathOf(LaunchedProgram program) =>
        Path.Combine(AppContext.BaseDirectory, NameOf(program), NameOf(program) + ".exe");

    private static string NameOf(LaunchedProgram program) => program == LaunchedProgram.Bank ? "LeakFindr" : "LeakFindrMail";

    private static bool IsOpen(string name)
    {
        Process[] running = Process.GetProcessesByName(name);
        foreach (Process process in running)
            process.Dispose();
        return running.Length > 0;
    }
}

using System.ComponentModel;
using System.Diagnostics;
using LeakFindr.Mail;

namespace LeakFindr.Launcher;

internal interface IMailAccess
{
    /// <summary>The folder with the saved messages, or null.</summary>
    string? Folder { get; }

    /// <summary>Remembers the folder and lets the mail program read it, and no longer the one before.</summary>
    /// <exception cref="MailFileException">Says why not.</exception>
    void Use(string folder);
}

/// <summary>What the mail program may open: its own program files, its settings, and the one folder with saved messages.</summary>
/// <param name="own">The launcher's settings, which hold the folder. The mail program cannot change them.</param>
/// <param name="mail">The mail program's settings.</param>
internal sealed class MailAccess(MailSandbox sandbox, MailSettingsStore own, MailSettingsStore mail) : IMailAccess
{
    private const string NotStarted = "Windows could not start the mail program in its sandbox.";

    // Folders that hold far more than saved messages.
    private static readonly string[] TooWide =
    [
        .. new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        }.Select(Environment.GetFolderPath).Where(p => p.Length > 0),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
    ];

    /// <remarks>
    /// Taken from the mail program's settings only when the launcher has none yet. That was before there was a sandbox,
    /// and the sandbox is never started before the launcher has saved its own.
    /// </remarks>
    public string? Folder => own.Exists ? own.Load().Folder : mail.Load().Folder;

    public void Use(string folder)
    {
        folder = Checked(folder);
        string? before = Folder;
        Try(() => sandbox.Allow(folder), "Windows could not give the mail program access to that folder.");
        own.Save(new MailSettings(folder));
        if (before is null || string.Equals(before, folder, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(before))
            return;
        Try(() => sandbox.Withdraw(before), "The new folder is used, but the mail program can still read the one before.");
    }

    /// <summary>Starts the mail program in the sandbox, on the folder.</summary>
    /// <exception cref="MailFileException">Says why not.</exception>
    public Process Start(string program)
    {
        string folder = Prepare(program);
        Process? started = null;
        Try(() => started = sandbox.Start(program, folder), NotStarted);
        return started!;
    }

    /// <summary>Gives the sandbox all the access it will have.</summary>
    /// <returns>The folder with the saved messages.</returns>
    internal string Prepare(string program)
    {
        Use(Folder ?? throw new MailFileException("Choose the folder with your saved messages first."));
        Try(
            () =>
            {
                Directory.CreateDirectory(mail.Location);
                sandbox.Allow(mail.Location, change: true);
                sandbox.Allow(Path.GetDirectoryName(program)!);
            },
            NotStarted);
        return own.Load().Folder!;
    }

    private static string Checked(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder))
            throw new MailFileException("The folder with your saved messages is not there. Choose it again.");
        if (Path.GetPathRoot(folder) == folder || TooWide.Any(place => IsIn(place, folder))
            || IsIn(folder, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)))
            throw new MailFileException("That folder holds more than saved messages. Choose one just for them.");
        return folder;
    }

    private static bool IsIn(string path, string folder) =>
        (Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void Try(Action action, string otherwise)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            throw new MailFileException(otherwise);
        }
    }
}

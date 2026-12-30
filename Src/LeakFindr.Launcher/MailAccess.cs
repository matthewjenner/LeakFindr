using System.ComponentModel;
using System.Diagnostics;
using LeakFindr.Mail;

namespace LeakFindr.Launcher;

internal interface IMailAccess
{
    /// <summary>The folder with the saved messages, or null.</summary>
    string? Folder { get; }

    /// <summary>The mailboxes Outlook keeps on this PC. With one chosen, the folder is not read.</summary>
    IReadOnlyList<Mailbox> Mailboxes { get; }

    /// <summary>Remembers the folder and lets the mail program read it, and no longer the one before.</summary>
    /// <exception cref="MailFileException">Says why not.</exception>
    void Use(string folder);

    /// <summary>Remembers which mailboxes to read. The mail program can open those and no others.</summary>
    /// <exception cref="MailFileException">Says why not.</exception>
    void Choose(IReadOnlyList<string> paths);
}

internal sealed record Mailbox(string Path, bool IsChosen)
{
    /// <summary>Usually the mail address.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>What the mail program may open: its own program files, its settings, and the chosen mail.</summary>
/// <param name="own">The launcher's settings, which hold what to read. The mail program cannot change them.</param>
/// <param name="mail">The mail program's settings.</param>
/// <param name="outlook">The folder in which Outlook keeps its mailbox files.</param>
internal sealed class MailAccess(MailSandbox sandbox, MailSettingsStore own, MailSettingsStore mail, string outlook) : IMailAccess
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

    public string? Folder => Saved.Folder;

    public IReadOnlyList<Mailbox> Mailboxes
    {
        get
        {
            MailSettings saved = Saved;
            return [.. MailboxFiles().Select(f => new Mailbox(f, WasChosen(saved, f)))];
        }
    }

    /// <remarks>
    /// The folder is taken from the mail program's settings only when the launcher has none of its own yet. That was before
    /// there was a sandbox, and the sandbox is never started before the launcher has saved its own.
    /// </remarks>
    private MailSettings Saved => own.Exists ? own.Load() : new MailSettings(mail.Load().Folder);

    public void Use(string folder)
    {
        folder = Checked(folder);
        MailSettings saved = Saved;
        Try(() => sandbox.Allow(folder), "Windows could not give the mail program access to that folder.");
        own.Save(saved with { Folder = folder });
        if (saved.Folder is not { } before || string.Equals(before, folder, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(before))
            return;
        Try(() => sandbox.Withdraw(before), "The new folder is used, but the mail program can still read the one before.");
    }

    public void Choose(IReadOnlyList<string> paths)
    {
        MailSettings saved = Saved;
        // Only what is really in Outlook's folder.
        string[] files = MailboxFiles(), chosen = [.. files.Where(f => paths.Contains(f, StringComparer.OrdinalIgnoreCase))];
        Try(
            () =>
            {
                foreach (string file in files.Except(chosen).Where(f => WasChosen(saved, f)))
                    sandbox.AllowFile(file, read: false);
                foreach (string file in chosen)
                    sandbox.AllowFile(file, read: true);
            },
            "Windows could not change which mailboxes the mail program can read.");
        own.Save(saved with { Mailboxes = chosen });
    }

    /// <summary>Starts the mail program in the sandbox, on the chosen mail.</summary>
    /// <exception cref="MailFileException">Says why not.</exception>
    public Process Start(string program)
    {
        string[] places = Prepare(program);
        Process? started = null;
        Try(() => started = sandbox.Start(program, places), NotStarted);
        return started!;
    }

    /// <summary>Gives the sandbox all the access it will have.</summary>
    /// <returns>The mailbox files, or the folder with the saved messages when none is chosen.</returns>
    internal string[] Prepare(string program)
    {
        // Again each time: Outlook may have made a file anew.
        string[] places = [.. Mailboxes.Where(m => m.IsChosen).Select(m => m.Path)];
        if (places.Length > 0)
        {
            Choose(places);
        }
        else
        {
            Use(Folder ?? throw new MailFileException("Choose the folder with your saved messages first."));
            places = [Folder!];
        }
        Try(
            () =>
            {
                Directory.CreateDirectory(mail.Location);
                sandbox.Allow(mail.Location, change: true);
                sandbox.Allow(Path.GetDirectoryName(program)!);
            },
            NotStarted);
        return places;
    }

    private static bool WasChosen(MailSettings saved, string file) => saved.Mailboxes?.Contains(file, StringComparer.OrdinalIgnoreCase) == true;

    private string[] MailboxFiles()
    {
        try
        {
            return Directory.Exists(outlook)
                ? [.. Directory.EnumerateFiles(outlook).Where(IsMailbox).Order(StringComparer.OrdinalIgnoreCase)]
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsMailbox(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ost" or ".pst";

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

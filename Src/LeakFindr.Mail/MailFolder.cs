namespace LeakFindr.Mail;

/// <param name="Unreadable">Files that are damaged, too large, or not messages after all.</param>
public sealed record MailFolderContent(IReadOnlyList<MailMessage> Messages, int Unreadable);

/// <summary>Reads the messages a person saved to a folder. Only ever opens files for reading, and changes nothing.</summary>
public static class MailFolder
{
    /// <summary>What mail services let through is smaller than this.</summary>
    private const int MaxLength = 100 * 1024 * 1024;

    /// <exception cref="MailFileException">There is no such folder, or this is a Claude Code session.</exception>
    public static MailFolderContent Read(string folder, CancellationToken stop = default) =>
        Read(folder, Environment.GetEnvironmentVariable, stop);

    /// <param name="readVariable">Reads an environment variable. Internal, so a front end cannot pass its own.</param>
    internal static MailFolderContent Read(string folder, Func<string, string?> readVariable, CancellationToken stop)
    {
        ClaudeSession.Refuse(readVariable);
        if (!Directory.Exists(folder))
            throw new MailFileException("There is no folder with that name.");

        var messages = new List<MailMessage>();
        int unreadable = 0;
        foreach (string path in Directory.EnumerateFiles(folder, "*.msg"))
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                messages.Add(MsgFile.Read(Load(path)));
            }
            catch (Exception e) when (e is MailFileException or IOException or UnauthorizedAccessException)
            {
                unreadable++;
            }
        }
        return new MailFolderContent(messages, unreadable);
    }

    private static byte[] Load(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > MaxLength)
            throw new MailFileException("This file is too large to be a message.");
        byte[] content = new byte[file.Length];
        file.ReadExactly(content);
        return content;
    }
}

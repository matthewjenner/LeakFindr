namespace LeakFindr.Mail;

/// <param name="Unreadable">Files and messages that are damaged, too large, or not messages after all.</param>
/// <param name="LeftOut">Messages in the folders of a mailbox for deleted, junk, sent and unfinished mail.</param>
/// <param name="Repeated">Messages that were found before, such as in another mailbox.</param>
public sealed record MailFolderContent(IReadOnlyList<MailMessage> Messages, int Unreadable, int LeftOut = 0, int Repeated = 0);

/// <summary>
/// Reads the messages a person saved to a folder, and the files in which Outlook keeps whole mailboxes. Only ever opens
/// files for reading, and changes nothing.
/// </summary>
public static class MailFolder
{
    /// <summary>What mail services let through is smaller than this.</summary>
    private const int MaxLength = 100 * 1024 * 1024;

    // Of a whole mailbox, only this much of each text is kept in memory: the beginning, and the end with its small print.
    private const int LongestStart = 20_000;
    private const int LongestEnd = 2_000;

    /// <summary>Whether a file is one in which Outlook keeps a mailbox, by its name.</summary>
    public static bool IsMailbox(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ost" or ".pst";

    /// <param name="places">Folders, and mailbox files.</param>
    /// <exception cref="MailFileException">One of them is not there or cannot be read, or this is a Claude Code session.</exception>
    public static MailFolderContent Read(IReadOnlyList<string> places, CancellationToken stop = default) =>
        Read(places, Environment.GetEnvironmentVariable, stop);

    /// <param name="readVariable">Reads an environment variable. Internal, so a front end cannot pass its own.</param>
    internal static MailFolderContent Read(IReadOnlyList<string> places, Func<string, string?> readVariable, CancellationToken stop)
    {
        ClaudeSession.Refuse(readVariable);
        var messages = new List<MailMessage>();
        int unreadable = 0, leftOut = 0;
        foreach (string place in places)
        {
            if (IsMailbox(place))
            {
                ReadMailbox(place);
                continue;
            }
            if (!Directory.Exists(place))
                throw new MailFileException("There is no folder with that name.");
            ReadSaved(place);
            foreach (string mailbox in Directory.EnumerateFiles(place).Where(IsMailbox))
                ReadMailbox(mailbox);
        }
        List<MailMessage> once = Once(messages);
        return new MailFolderContent(once, unreadable, leftOut, messages.Count - once.Count);

        void ReadSaved(string folder)
        {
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
        }

        void ReadMailbox(string path)
        {
            using FileStream file = Open(path);
            var mailbox = new MailboxFile(file, stop);
            List<MailboxFile.Node> nodes = mailbox.Messages(out int others);
            leftOut += others;
            // Half of the processors, so that the computer stays usable.
            foreach ((MailMessage? message, bool damaged) in nodes.AsParallel().AsOrdered().WithCancellation(stop)
                .WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount / 2)).Select(n => ReadOne(mailbox, n)))
            {
                if (message is not null)
                    messages.Add(message);
                else if (damaged)
                    unreadable++;
            }
        }
    }

    private static (MailMessage?, bool Damaged) ReadOne(MailboxFile mailbox, MailboxFile.Node node)
    {
        try
        {
            MailMessage? message = mailbox.Read(node);
            return (message is { Text.Length: > LongestStart + LongestEnd }
                ? message with { Text = message.Text[..LongestStart] + "\n" + message.Text[^LongestEnd..] } : message, false);
        }
        catch (Exception e) when (e is MailFileException or IOException)
        {
            return (null, true);
        }
    }

    /// <summary>
    /// Each message once, with everyone any copy went to. A copy that failed the sender check stays apart, so that a forged
    /// one cannot stand in for the real one.
    /// </summary>
    private static List<MailMessage> Once(List<MailMessage> messages)
    {
        var found = new Dictionary<(string, string, bool), int>();
        var once = new List<MailMessage>(messages.Count);
        foreach (MailMessage message in messages)
        {
            var key = (message.Id, message.SenderAddress, message.SenderCheck == SenderCheck.Failed);
            if (message.Id.Length == 0)
            {
                once.Add(message);
            }
            else if (found.TryAdd(key, once.Count))
            {
                once.Add(message);
            }
            else
            {
                MailMessage first = once[found[key]];
                once[found[key]] = first with { Recipients = [.. first.Recipients.Union(message.Recipients)] };
            }
        }
        return once;
    }

    /// <summary>Fails while Outlook has it open, rather than reading what is being changed.</summary>
    internal static FileStream Open(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33)
        {
            throw new MailFileException("Outlook still has this mailbox open. Close Outlook, wait a minute and try again.");
        }
        catch (IOException)
        {
            throw new MailFileException("A mailbox is not there anymore, or cannot be read.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new MailFileException("Windows does not allow reading a mailbox.");
        }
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

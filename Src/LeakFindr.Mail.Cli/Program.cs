using System.Globalization;
using System.Text;

namespace LeakFindr.Mail.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        // Subjects are full of characters that the console's own encoding does not have.
        Console.OutputEncoding = Encoding.UTF8;
        return MailCli.Run(args, Console.Out, folder => MailFolder.Read(folder));
    }
}

/// <summary>
/// Says how much of the saved mail could be understood. The counts hold nothing from the mail, so they can be shared;
/// what the messages say is shown only when asked for.
/// </summary>
internal static class MailCli
{
    private const string Show = "--show";

    public static int Run(string[] args, TextWriter output, Func<string, MailFolderContent> read)
    {
        string[] folders = [.. args.Where(a => a != Show)];
        if (folders.Length != 1 || folders[0].StartsWith('-'))
        {
            output.WriteLine("Usage: leakfindr-mail-cli <folder> [--show]");
            output.WriteLine("Counts what could be read from the messages in a folder. --show also lists them, for your eyes only.");
            return 1;
        }
        try
        {
            MailFolderContent content = read(folders[0]);
            if (args.Contains(Show))
                List(content.Messages, output);
            Count(content, output);
            return content.Messages.Count > 0 ? 0 : 1;
        }
        catch (MailFileException error)
        {
            output.WriteLine("error: " + error.Message);
        }
        catch (Exception error)
        {
            // Only the kind of error: its message could quote the mail.
            output.WriteLine("error: " + error.GetType().Name);
        }
        return 1;
    }

    private static void List(IReadOnlyList<MailMessage> messages, TextWriter output)
    {
        output.WriteLine("YOUR MAIL: do not share this part.");
        foreach (MailMessage message in messages.OrderByDescending(m => m.Date))
        {
            output.WriteLine();
            output.WriteLine("  From:    " + message.SenderName + " <" + message.SenderAddress + ">");
            output.WriteLine("  To:      " + string.Join(", ", message.Recipients));
            output.WriteLine("  Date:    " + message.Date?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            output.WriteLine("  Subject: " + message.Subject);
        }
        output.WriteLine();
        output.WriteLine("END OF YOUR MAIL. The counts below are safe to share.");
        output.WriteLine();
    }

    private static void Count(MailFolderContent content, TextWriter output)
    {
        IReadOnlyList<MailMessage> all = content.Messages;
        output.WriteLine($"Messages read: {all.Count}. Files that could not be read: {content.Unreadable}.");
        Line("sender", m => m.SenderAddress.Length > 0);
        Line("recipient", m => m.Recipients.Count > 0);
        Line("date", m => m.Date is not null);
        Line("subject", m => m.Subject.Length > 0);
        Line("text", m => m.Text.Length > 0);
        Line("headers", m => m.HasHeaders);
        Line("way to unsubscribe", m => m.CanUnsubscribe);
        Line("sent in bulk", m => m.IsBulk);
        Line("sender check passed", m => m.SenderCheck == SenderCheck.Passed);
        Line("sender check failed", m => m.SenderCheck == SenderCheck.Failed);

        void Line(string what, Func<MailMessage, bool> has) => output.WriteLine($"  {what + ":",-22}{all.Count(has)}");
    }
}

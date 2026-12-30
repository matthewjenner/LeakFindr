using System.Globalization;
using System.Text;

namespace LeakFindr.Mail.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        // Subjects are full of characters that the console's own encoding does not have.
        Console.OutputEncoding = Encoding.UTF8;
        if (args is [MailCli.CheckOutlook, ..])
            return MailCli.Check(args[1..], Console.Out, MailboxCheck.Run);
        return MailCli.Run(args, Console.Out, place => MailFolder.Read([place]), Saved, Console.ReadLine, DateOnly.FromDateTime(DateTime.Now));
    }

    private static MailSettings Saved() => new(MailSettingsStore.ForLauncher().Load().Folder, MailSettingsStore.ForMail().Load().OldAddress);
}

/// <summary>
/// Says how much of the saved mail could be understood, and what was found. The counts hold nothing from the mail, so
/// they can be shared; anything from the messages is shown only when asked for.
/// </summary>
internal static class MailCli
{
    internal const string CheckOutlook = "--check-outlook";
    private const string Show = "--show";
    private const string ShowMail = "--mail";

    /// <summary>Whether Outlook's own files could be read where they are: in the usual folder, unless another is named.</summary>
    public static int Check(string[] args, TextWriter output, Func<string, TextWriter, bool> check)
    {
        if (args.Length > 1 || args.Any(a => a.StartsWith('-')))
            return Explain(output);
        try
        {
            return check(args.FirstOrDefault() ?? MailboxCheck.UsualFolder, output) ? 0 : 1;
        }
        catch (Exception error)
        {
            output.WriteLine("error: " + FindingText.Problem(error));
            return 1;
        }
    }

    /// <param name="settings">What the launcher and the mail window have saved. Used here, never changed.</param>
    /// <param name="ask">Reads one line from the person at the keyboard.</param>
    public static int Run(
        string[] args, TextWriter output, Func<string, MailFolderContent> read, Func<MailSettings> settings, Func<string?> ask, DateOnly today)
    {
        string[] folders = [.. args.Where(a => a is not (Show or ShowMail))];
        if (folders.Length > 1 || folders.Any(f => f.StartsWith('-')))
            return Explain(output);
        try
        {
            MailSettings saved = settings();
            if ((folders.FirstOrDefault() ?? saved.Folder) is not { } folder)
                return Explain(output);
            MailFolderContent content = read(folder);
            bool show = args.Contains(Show), showMail = args.Contains(ShowMail);
            string? oldAddress = show && content.Messages.Count > 0 ? saved.OldAddress ?? AskOldAddress(output, ask) : null;
            Findings found = Findings.From(content.Messages, oldAddress, today);
            if (show || showMail)
            {
                output.WriteLine("YOUR MAIL: do not share this part.");
                if (showMail)
                    List(content.Messages, output);
                if (show)
                    List(found, oldAddress is not null, output);
                output.WriteLine();
                output.WriteLine("END OF YOUR MAIL. The counts below are safe to share.");
                output.WriteLine();
            }
            Count(content, output);
            Count(found, oldAddress is not null, output);
            return content.Messages.Count > 0 ? 0 : 1;
        }
        catch (Exception error)
        {
            output.WriteLine("error: " + FindingText.Problem(error));
            return 1;
        }
    }

    private static int Explain(TextWriter output)
    {
        output.WriteLine("Usage: leakfindr-mail-cli [folder] [--show] [--mail]");
        output.WriteLine("Counts what could be read from the messages in a folder, and from Outlook's mailbox files in it: the one");
        output.WriteLine("chosen in the launcher, unless you name another. For your eyes only:");
        output.WriteLine("  --show  lists subscriptions, junk, and accounts to move from an old address");
        output.WriteLine("  --mail  lists every message");
        output.WriteLine("Or: leakfindr-mail-cli --check-outlook [folder]");
        output.WriteLine("Checks whether Outlook's own mailbox files could be read. Close Outlook first. Safe to share.");
        return 1;
    }

    // Asked rather than given on the command line, which the shell would keep in its history.
    private static string? AskOldAddress(TextWriter output, Func<string?> ask)
    {
        output.WriteLine("Which old address do you want to move accounts away from? It is not stored. Enter skips this.");
        while (true)
        {
            string? answer = ask()?.Trim();
            if (string.IsNullOrEmpty(answer))
                return null;
            if (MailSettings.IsAddress(answer))
                return answer;
            output.WriteLine("That is not a mail address. Try again, or press Enter to skip.");
        }
    }

    private static void List(Findings found, bool withAccounts, TextWriter output)
    {
        Title("SUBSCRIPTIONS", found.Subscriptions.Count);
        foreach (SubscriptionFound subscription in found.Subscriptions)
            Item(subscription.Name, subscription.From, FindingText.Describe(subscription), FindingText.Why(subscription));
        Title("JUNK, the most frequent first", found.Junk.Count);
        foreach (JunkFound junk in found.Junk)
            Item(junk.Name, junk.From, FindingText.Describe(junk), FindingText.Advice(junk));
        if (!withAccounts)
            return;
        Title("ACCOUNTS TO MOVE. Five at a time is plenty", found.Accounts.Count);
        foreach (IGrouping<Priority, AccountFound> group in found.Accounts.GroupBy(a => a.Priority))
        {
            output.WriteLine();
            output.WriteLine("  " + FindingText.Describe(group.Key));
            foreach (AccountFound account in group)
                output.WriteLine($"    [ ] {account.Name} <{account.From}>, {FindingText.Describe(account)}");
        }
        Title("SEEM TO BE MOVED ALREADY", found.Moved.Count);
        foreach (AccountFound account in found.Moved)
            output.WriteLine($"    [x] {account.Name} <{account.From}>");

        void Title(string title, int count)
        {
            output.WriteLine();
            output.WriteLine($"{title}: {count}");
        }

        void Item(string name, string from, string facts, string advice)
        {
            output.WriteLine();
            output.WriteLine($"  {name} <{from}>");
            output.WriteLine("    " + facts);
            output.WriteLine("    " + advice);
        }
    }

    private static void Count(Findings found, bool withAccounts, TextWriter output)
    {
        output.WriteLine($"Subscriptions found: {found.Subscriptions.Count}. Senders of junk: {found.Junk.Count}.");
        if (found.Junk.Count > 0)
            output.WriteLine("Unsubscribing from them. " + FindingText.Ways(found.Junk));
        if (withAccounts)
            output.WriteLine($"Accounts to move: {found.Accounts.Count}. Moved already: {found.Moved.Count}.");
    }

    private static void List(IReadOnlyList<MailMessage> messages, TextWriter output)
    {
        foreach (MailMessage message in messages.OrderByDescending(m => m.Date))
        {
            output.WriteLine();
            output.WriteLine("  From:    " + message.SenderName + " <" + message.SenderAddress + ">");
            output.WriteLine("  To:      " + string.Join(", ", message.Recipients));
            output.WriteLine("  Date:    " + message.Date?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            output.WriteLine("  Subject: " + message.Subject);
        }
    }

    private static void Count(MailFolderContent content, TextWriter output)
    {
        IReadOnlyList<MailMessage> all = content.Messages;
        output.WriteLine($"Messages read: {all.Count}. Could not be read: {content.Unreadable}.");
        if (content.LeftOut + content.Repeated > 0)
            output.WriteLine($"Left out: {content.LeftOut} in deleted, junk, sent and draft folders, {content.Repeated} found more than once.");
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

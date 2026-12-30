namespace LeakFindr.Mail;

/// <summary>
/// Says whether Outlook's own mailbox files could be read where they are. What it says is safe to share, so it numbers the
/// files: their names are usually mail addresses.
/// </summary>
public static class MailboxCheck
{
    /// <summary>Where Outlook keeps them unless told otherwise.</summary>
    public static string UsualFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Outlook");

    /// <returns>True when every file could be read.</returns>
    /// <exception cref="MailFileException">There is nothing to check, or this is a Claude Code session.</exception>
    public static bool Run(string folder, TextWriter output) => Run(folder, output, Environment.GetEnvironmentVariable);

    /// <param name="readVariable">Reads an environment variable. Internal, so a front end cannot pass its own.</param>
    internal static bool Run(string folder, TextWriter output, Func<string, string?> readVariable)
    {
        ClaudeSession.Refuse(readVariable);
        if (!Directory.Exists(folder))
            throw new MailFileException("There is no folder with that name.");
        string[] files = [.. Directory.EnumerateFiles(folder).Where(f => Kind(f) is ".ost" or ".pst").Order(StringComparer.OrdinalIgnoreCase)];
        if (files.Length == 0)
            throw new MailFileException("There are no Outlook mailbox files in that folder.");

        output.WriteLine("Safe to share: no names, subjects or addresses. Nothing is changed.");
        bool all = true;
        for (int i = 0; i < files.Length; i++)
        {
            output.WriteLine();
            all &= Check(i + 1, files[i], output);
        }
        return all;
    }

    private static string Kind(string file) => Path.GetExtension(file).ToLowerInvariant();

    private static bool Check(int number, string path, TextWriter output)
    {
        output.Write($"File {number} ({Kind(path)}");
        try
        {
            // Fails while Outlook has it open, rather than reading what is being changed.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            output.WriteLine(FormattableString.Invariant($", {file.Length / 1048576.0:0.0} MB)"));
            MailboxCounts counts = new MailboxFile(file).Count();
            output.WriteLine($"  Format {counts.Version}, encoding {counts.Encoding}");
            output.WriteLine($"  Folders: {counts.Folders}. Search folders: {counts.SearchFolders}.");
            output.WriteLine($"  Messages: {counts.Messages}. With content: {counts.WithContent}.");
            output.WriteLine($"  Content tried: {counts.Tried}. Recognized: {counts.Recognized}.");
            bool good = counts.WithContent == counts.Messages && counts.Recognized == counts.Tried;
            output.WriteLine(counts.Messages == 0 ? "  Result: readable, but it holds no messages."
                : good ? "  Result: looks readable." : "  Result: only partly readable.");
            return good;
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33)
        {
            output.WriteLine(")");
            output.WriteLine("  Result: in use. Close Outlook, wait a minute and try again.");
        }
        catch (UnauthorizedAccessException)
        {
            output.WriteLine(")");
            output.WriteLine("  Result: Windows does not allow reading it.");
        }
        catch (Exception e) when (e is MailFileException or IOException)
        {
            output.WriteLine("  Result: " + FindingText.Problem(e));
        }
        return false;
    }
}

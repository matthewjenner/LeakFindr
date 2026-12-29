namespace LeakFindr.Mail;

/// <summary>Claude never sees real mail, nor the address it went to.</summary>
internal static class ClaudeSession
{
    // Claude Code sets these for every command it runs, and child processes inherit them.
    private static readonly string[] Variables = ["CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT"];

    /// <param name="readVariable">Reads an environment variable.</param>
    /// <exception cref="MailFileException">This is a Claude Code session.</exception>
    public static void Refuse(Func<string, string?> readVariable)
    {
        if (Variables.Any(name => !string.IsNullOrEmpty(readVariable(name))))
            throw new MailFileException("Mail is not read in a Claude Code session. Open your own terminal.");
    }
}

using System.Text.Json;

namespace LeakFindr.Mail;

/// <param name="Folder">Where the saved messages are.</param>
/// <param name="OldAddress">The address to move accounts away from.</param>
/// <param name="Mailboxes">The files of the Outlook mailboxes to read. With any, the folder is not read.</param>
/// <param name="Sorting">How each list of the mail window is sorted, by the list's name, and the period that is shown.</param>
public sealed record MailSettings(
    string? Folder = null,
    string? OldAddress = null,
    IReadOnlyList<string>? Mailboxes = null,
    IReadOnlyDictionary<string, string>? Sorting = null)
{
    public static bool IsAddress(string text) =>
        text.IndexOf('@') is > 0 and int at && at < text.Length - 1 && text.LastIndexOf('@') == at && !text.Any(char.IsWhiteSpace);
}

/// <summary>
/// Remembers what would otherwise be typed every time, and nothing from the mail. There are two files, each in its own
/// folder and apart from the bank app's: the mail program keeps the old address, the launcher keeps what to read.
/// </summary>
/// <remarks>
/// The sandboxed mail program can change its own file, so the launcher must not take what to read from there: it
/// gives access to that. This file is compiled into the launcher too.
/// </remarks>
public sealed class MailSettingsStore
{
    private readonly string _file;
    private readonly Func<string, string?> _readVariable;

    /// <param name="readVariable">Reads an environment variable. Internal, so a front end cannot pass its own.</param>
    internal MailSettingsStore(string file, Func<string, string?> readVariable)
    {
        _file = file;
        _readVariable = readVariable;
    }

    /// <summary>The mail program's own settings.</summary>
    public static MailSettingsStore ForMail() => For("LeakFindrMail");

    /// <summary>The launcher's, which the mail program cannot change.</summary>
    public static MailSettingsStore ForLauncher() => For("LeakFindrLauncher");

    /// <summary>The folder the file is in.</summary>
    internal string Location => Path.GetDirectoryName(_file)!;

    /// <summary>Something was saved before, readable or not.</summary>
    internal bool Exists => File.Exists(_file);

    // Not verified: in the sandbox the folder above it cannot be looked at, and the answer would be empty.
    private static MailSettingsStore For(string folder) => new(
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), folder, "settings.json"),
        Environment.GetEnvironmentVariable);

    /// <summary>What was saved, or empty settings when there are none or they cannot be read.</summary>
    /// <exception cref="MailFileException">This is a Claude Code session.</exception>
    public MailSettings Load()
    {
        ClaudeSession.Refuse(_readVariable);
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<MailSettings>(File.ReadAllText(_file)) ?? new() : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <exception cref="MailFileException">They could not be saved, or this is a Claude Code session.</exception>
    public void Save(MailSettings settings)
    {
        ClaudeSession.Refuse(_readVariable);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new MailFileException("The settings could not be saved.");
        }
    }
}

using System.Text.Json;

namespace LeakFindr.Mail;

/// <param name="Folder">Where the saved messages are.</param>
/// <param name="OldAddress">The address to move accounts away from.</param>
public sealed record MailSettings(string? Folder = null, string? OldAddress = null)
{
    public static bool IsAddress(string text) =>
        text.IndexOf('@') is > 0 and int at && at < text.Length - 1 && text.LastIndexOf('@') == at && !text.Any(char.IsWhiteSpace);
}

/// <summary>
/// Remembers what would otherwise be typed every time. This is all the mail program ever writes: two settings, and
/// nothing from the mail. The file has its own folder, apart from the bank app's.
/// </summary>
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

    public static MailSettingsStore ForThisUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LeakFindrMail", "settings.json"),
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

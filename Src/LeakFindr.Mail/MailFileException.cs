namespace LeakFindr.Mail;

/// <summary>Something about the saved mail or its settings does not work. The message says nothing about what is in it.</summary>
public sealed class MailFileException(string message) : Exception(message);

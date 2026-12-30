namespace LeakFindr.Mail;

/// <summary>What the receiving mail server found out about who really sent a message.</summary>
public enum SenderCheck
{
    /// <summary>The message does not say.</summary>
    Unknown,
    Passed,

    /// <summary>It did not come from who it says it is from.</summary>
    Failed,
}

/// <summary>
/// One saved message, reduced to plain text. No HTML, attachments, images or links that could be followed, and no
/// invisible characters.
/// </summary>
/// <param name="SenderAddress">Lower case; empty when unknown.</param>
/// <param name="Recipients">Every address it was sent to, lower case.</param>
/// <param name="CanUnsubscribe">The sender offers a way to unsubscribe.</param>
/// <param name="IsBulk">Sent to a list rather than to one person.</param>
/// <param name="Id">What the sender's mail program numbered it with; the same in every copy. Empty when unknown.</param>
public sealed record MailMessage(
    string SenderName,
    string SenderAddress,
    IReadOnlyList<string> Recipients,
    DateTimeOffset? Date,
    string Subject,
    string Text,
    bool HasHeaders,
    bool CanUnsubscribe,
    bool IsBulk,
    SenderCheck SenderCheck,
    string Id = "");

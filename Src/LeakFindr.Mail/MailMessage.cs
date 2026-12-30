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

/// <summary>How a sender can be told to stop, as the headers say. The easier, the higher.</summary>
public enum UnsubscribeBy
{
    /// <summary>The headers do not say. There can still be a link in the text.</summary>
    None,

    /// <summary>With a mail to an address made for it.</summary>
    Mail,

    /// <summary>On a web page.</summary>
    Page,

    /// <summary>With one web request and nothing to fill in (RFC 8058).</summary>
    OneClick,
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
/// <param name="UnsubscribeBy">The way only. Where it leads is not kept.</param>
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
    string Id = "",
    UnsubscribeBy UnsubscribeBy = UnsubscribeBy.None);

using System.Globalization;
using System.Text;

namespace LeakFindr.Mail;

/// <summary>
/// The properties Outlook keeps of a message, wherever they are stored, and the message they make. The numbers are from
/// Microsoft's MS-OXPROPS.
/// </summary>
internal abstract class MessageProperties
{
    public const ushort RecipientAddress = 0x3003;
    public const ushort RecipientMailAddress = 0x39FE;
    public const int MaxRecipients = 100;

    protected const ushort Number = 0x0003;
    protected const ushort Time = 0x0040;
    protected const ushort OldText = 0x001E;
    protected const ushort UnicodeText = 0x001F;
    protected const ushort Binary = 0x0102;

    private const ushort Subject = 0x0037;
    private const ushort SentAt = 0x0039;
    private const ushort SentForName = 0x0042;
    private const ushort SentForAddress = 0x0065;
    private const ushort Headers = 0x007D;
    private const ushort SenderName = 0x0C1A;
    private const ushort SenderAddress = 0x0C1F;
    private const ushort DeliveredAt = 0x0E06;
    private const ushort Body = 0x1000;
    private const ushort HtmlBody = 0x1013;
    private const ushort MessageId = 0x1035;
    private const ushort BodyCodePage = 0x3FDE;
    private const ushort TextCodePage = 0x3FFD;
    private const ushort SenderMailAddress = 0x5D01;
    private const ushort SentForMailAddress = 0x5D02;

    private const int Utf8 = 65001;
    private const int WesternEuropean = 1252;

    /// <param name="stored">What the recipients' own properties say.</param>
    public MailMessage ToMessage(IEnumerable<string> stored)
    {
        var headers = new MailHeaders(Text(Headers) ?? "");

        // What the message itself says comes first. An address without an @ is one inside a company's own directory.
        string sender = headers.From
            ?? new[] { SentForMailAddress, SenderMailAddress, SentForAddress, SenderAddress }
                .SelectMany(id => MailHeaders.AddressesIn(Text(id) ?? "")).FirstOrDefault() ?? "";

        string text = PlainText.Clean(Text(Body) ?? "", keepLines: true);
        string subject = Text(Subject) ?? "";
        // In a mailbox file, a mark and a number that says how long "RE: " is can come first.
        if (subject.Length > 1 && subject[0] == 1)
            subject = subject[2..];
        return new MailMessage(
            PlainText.Clean(Text(SentForName) ?? Text(SenderName) ?? ""),
            sender,
            [.. headers.Recipients.Concat(stored.SelectMany(MailHeaders.AddressesIn)).Distinct()],
            Date(DeliveredAt) ?? Date(SentAt) ?? DateIn(headers),
            PlainText.Clean(subject),
            text.Length > 0 ? text : PlainText.FromHtml(Html() ?? ""),
            headers.Any,
            headers.CanUnsubscribe,
            headers.IsBulk,
            headers.SenderCheck,
            PlainText.Clean(Text(MessageId) ?? headers.MessageId ?? ""),
            headers.UnsubscribeBy);
    }

    public string? Text(ushort id)
    {
        if (Long(id, UnicodeText) is { } unicode)
            return Encoding.Unicode.GetString(unicode).TrimEnd('\0');
        return Long(id, OldText) is { } old ? EncodingFrom(TextCodePage, WesternEuropean).GetString(old).TrimEnd('\0') : null;
    }

    /// <summary>A property too long for the list of properties itself, or null.</summary>
    protected abstract byte[]? Long(ushort id, ushort type);

    /// <summary>A number or a time, or null.</summary>
    protected abstract long? Short(ushort id, ushort type);

    private string? Html() =>
        Long(HtmlBody, Binary) is { } html ? EncodingFrom(BodyCodePage, Utf8).GetString(html) : Text(HtmlBody);

    private DateTimeOffset? Date(ushort id) =>
        Short(id, Time) is > 0 and long ticks && ticks <= DateTime.MaxValue.ToFileTimeUtc() ? DateTimeOffset.FromFileTime(ticks).ToUniversalTime() : null;

    private static DateTimeOffset? DateIn(MailHeaders headers) =>
        DateTimeOffset.TryParse(headers.Date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date) ? date : null;

    private Encoding EncodingFrom(ushort id, int otherwise)
    {
        int codePage = (int)(Short(id, Number) ?? otherwise);
        if (codePage == Utf8)
            return Encoding.UTF8;
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.Latin1;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }
}

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace LeakFindr.Mail;

/// <summary>Reads a message saved from Outlook (.msg), as Microsoft's MS-OXMSG describes it. Attachments are never opened.</summary>
public static class MsgFile
{
    // Property numbers, from Microsoft's MS-OXPROPS.
    private const ushort Subject = 0x0037;
    private const ushort SentAt = 0x0039;
    private const ushort SentForName = 0x0042;
    private const ushort SentForAddress = 0x0065;
    private const ushort Headers = 0x007D;
    private const ushort SenderName = 0x0C1A;
    private const ushort SenderAddress = 0x0C1F;
    private const ushort DeliveredAt = 0x0E06;
    private const ushort Body = 0x1000;
    private const ushort Html = 0x1013;
    private const ushort RecipientAddress = 0x3003;
    private const ushort RecipientMailAddress = 0x39FE;
    private const ushort BodyCodePage = 0x3FDE;
    private const ushort TextCodePage = 0x3FFD;
    private const ushort SenderMailAddress = 0x5D01;
    private const ushort SentForMailAddress = 0x5D02;

    private const ushort Number = 0x0003;
    private const ushort Time = 0x0040;
    private const ushort OldText = 0x001E;
    private const ushort UnicodeText = 0x001F;
    private const ushort Binary = 0x0102;

    private const int Utf8 = 65001;
    private const int WesternEuropean = 1252;
    private const int MaxRecipients = 100;

    /// <exception cref="MailFileException">It is damaged, or not a message.</exception>
    public static MailMessage Read(byte[] file)
    {
        var container = new CompoundFile(file);
        var message = new Properties(container, container.Root, headerLength: 32);
        if (!message.Any)
            throw new MailFileException("This is not a saved Outlook message.");
        var headers = new MailHeaders(message.Text(Headers) ?? "");

        // What the message itself says comes first. An address without an @ is one inside a company's own directory.
        string sender = headers.From
            ?? new[] { SentForMailAddress, SenderMailAddress, SentForAddress, SenderAddress }
                .SelectMany(id => MailHeaders.AddressesIn(message.Text(id) ?? "")).FirstOrDefault() ?? "";

        IEnumerable<string> stored = container.Children(container.Root).Values
            .Where(e => e.Name.StartsWith("__recip_version1.0_", StringComparison.OrdinalIgnoreCase))
            .Take(MaxRecipients)
            .Select(e => new Properties(container, e, headerLength: 8))
            .SelectMany(p => MailHeaders.AddressesIn(p.Text(RecipientMailAddress) ?? p.Text(RecipientAddress) ?? ""));

        string text = PlainText.Clean(message.Text(Body) ?? "", keepLines: true);
        return new MailMessage(
            PlainText.Clean(message.Text(SentForName) ?? message.Text(SenderName) ?? ""),
            sender,
            [.. headers.Recipients.Concat(stored).Distinct()],
            message.Date(DeliveredAt) ?? message.Date(SentAt) ?? DateIn(headers),
            PlainText.Clean(message.Text(Subject) ?? ""),
            text.Length > 0 ? text : PlainText.FromHtml(message.Html() ?? ""),
            headers.Any,
            headers.CanUnsubscribe,
            headers.IsBulk,
            headers.SenderCheck);
    }

    private static DateTimeOffset? DateIn(MailHeaders headers) =>
        DateTimeOffset.TryParse(headers.Date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date) ? date : null;

    /// <summary>The properties of a message or of one recipient: short ones in one table, long ones each in a stream.</summary>
    private sealed class Properties
    {
        private readonly CompoundFile _container;
        private readonly Dictionary<string, CompoundFile.Entry> _streams;
        private readonly Dictionary<(ushort Id, ushort Type), long> _short = [];

        public Properties(CompoundFile container, CompoundFile.Entry storage, int headerLength)
        {
            _container = container;
            _streams = container.Children(storage);
            if (!_streams.TryGetValue("__properties_version1.0", out CompoundFile.Entry? table))
                return;
            Any = true;
            ReadOnlySpan<byte> entries = container.Read(table);
            for (int at = headerLength; at + 16 <= entries.Length; at += 16)
                _short.TryAdd(
                    (BinaryPrimitives.ReadUInt16LittleEndian(entries[(at + 2)..]), BinaryPrimitives.ReadUInt16LittleEndian(entries[at..])),
                    BinaryPrimitives.ReadInt64LittleEndian(entries[(at + 8)..]));
        }

        public bool Any { get; }

        public string? Text(ushort id)
        {
            if (Stream(id, UnicodeText) is { } unicode)
                return Encoding.Unicode.GetString(unicode).TrimEnd('\0');
            return Stream(id, OldText) is { } old ? EncodingFrom(TextCodePage, WesternEuropean).GetString(old).TrimEnd('\0') : null;
        }

        public string? Html() =>
            Stream(MsgFile.Html, Binary) is { } html ? EncodingFrom(BodyCodePage, Utf8).GetString(html) : Text(MsgFile.Html);

        public DateTimeOffset? Date(ushort id) =>
            _short.TryGetValue((id, Time), out long ticks) && ticks > 0 && ticks <= DateTime.MaxValue.ToFileTimeUtc()
                ? DateTimeOffset.FromFileTime(ticks).ToUniversalTime()
                : null;

        private byte[]? Stream(ushort id, ushort type) =>
            _streams.TryGetValue($"__substg1.0_{id:X4}{type:X4}", out CompoundFile.Entry? stream) ? _container.Read(stream) : null;

        private Encoding EncodingFrom(ushort id, int otherwise)
        {
            int codePage = _short.TryGetValue((id, Number), out long value) ? (int)value : otherwise;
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
}

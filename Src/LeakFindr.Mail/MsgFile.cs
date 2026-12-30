using System.Buffers.Binary;

namespace LeakFindr.Mail;

/// <summary>Reads a message saved from Outlook (.msg), as Microsoft's MS-OXMSG describes it. Attachments are never opened.</summary>
public static class MsgFile
{
    /// <exception cref="MailFileException">It is damaged, or not a message.</exception>
    public static MailMessage Read(byte[] file)
    {
        var container = new CompoundFile(file);
        var message = new Properties(container, container.Root, headerLength: 32);
        if (!message.Any)
            throw new MailFileException("This is not a saved Outlook message.");
        return message.ToMessage(container.Children(container.Root).Values
            .Where(e => e.Name.StartsWith("__recip_version1.0_", StringComparison.OrdinalIgnoreCase))
            .Take(MessageProperties.MaxRecipients)
            .Select(e => new Properties(container, e, headerLength: 8))
            .Select(p => p.Text(MessageProperties.RecipientMailAddress) ?? p.Text(MessageProperties.RecipientAddress) ?? ""));
    }

    /// <summary>The properties of a message or of one recipient: short ones in one table, long ones each in a stream.</summary>
    private sealed class Properties : MessageProperties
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

        protected override long? Short(ushort id, ushort type) => _short.TryGetValue((id, type), out long value) ? value : null;

        protected override byte[]? Long(ushort id, ushort type) =>
            _streams.TryGetValue($"__substg1.0_{id:X4}{type:X4}", out CompoundFile.Entry? stream) ? _container.Read(stream) : null;
    }
}

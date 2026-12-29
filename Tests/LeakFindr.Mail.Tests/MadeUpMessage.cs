using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace LeakFindr.Mail.Tests;

/// <summary>
/// Writes made-up messages with the code in Windows that Outlook uses for its files, so the reader is tested against
/// that and not against our own idea of the format.
/// </summary>
internal sealed class MadeUpMessage
{
    private const uint Create = 0x1000;
    private const uint ReadWriteAlone = 0x12;

    public const string Sender = "billing@streaming.example.com";
    public const string Recipient = "someone@example.com";

    public static readonly DateTime Sent = new(2026, 12, 1, 15, 30, 0, DateTimeKind.Utc);

    public string? Subject { get; set; } = "Your subscription renews soon";
    public string? SenderName { get; set; } = "Example Streaming";
    public string? SenderAddress { get; set; } = Sender;
    public string? Body { get; set; } = "Your plan renews on January 1 for $15.49.";
    public byte[]? Html { get; set; }
    public DateTime? Delivered { get; set; } = Sent;
    public string? StoredRecipient { get; set; }
    public int CodePage { get; set; } = 1252;
    public bool Unicode { get; set; } = true;
    public byte[]? Attachment { get; set; }

    public string? Headers { get; set; } =
        "Authentication-Results: mx.example.com; dkim=pass header.i=@streaming.example.com;\r\n\tspf=pass; dmarc=pass header.from=streaming.example.com\r\n"
        + "Delivered-To: " + Recipient + "\r\n"
        + "From: \"Example Streaming\" <" + Sender + ">\r\n"
        + "To: " + Recipient + "\r\n"
        + "List-Unsubscribe: <https://streaming.example.com/u>\r\n";

    public byte[] Write()
    {
        string path = Path.GetTempFileName();
        try
        {
            Marshal.ThrowExceptionForHR(StgCreateDocfile(path, Create | ReadWriteAlone, 0, out IStorage root));
            Fill(root);
            root.Commit(0);
            Marshal.FinalReleaseComObject(root);
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void Fill(IStorage root)
    {
        // A header, then 16 bytes for each: type, number, flags, value.
        var table = new MemoryStream();
        table.Write(new byte[32]);
        Short(table, 0x0003, 0x3FFD, CodePage);
        Short(table, 0x0003, 0x3FDE, CodePage);
        if (Delivered is { } delivered)
            Short(table, 0x0040, 0x0E06, delivered.ToFileTimeUtc());
        Stream(root, "__properties_version1.0", table.ToArray());

        Text(root, 0x0037, Subject);
        Text(root, 0x0042, SenderName);
        Text(root, 0x5D02, SenderAddress);
        Text(root, 0x007D, Headers);
        Text(root, 0x1000, Body);
        if (Html is not null)
            Stream(root, "__substg1.0_10130102", Html);
        if (StoredRecipient is not null)
        {
            IStorage recipient = Storage(root, "__recip_version1.0_#00000000");
            Stream(recipient, "__properties_version1.0", new byte[8]);
            Text(recipient, 0x39FE, StoredRecipient);
            Marshal.FinalReleaseComObject(recipient);
        }
        if (Attachment is not null)
        {
            IStorage attachment = Storage(root, "__attach_version1.0_#00000000");
            Stream(attachment, "__substg1.0_37010102", Attachment);
            Marshal.FinalReleaseComObject(attachment);
        }
    }

    private void Text(IStorage storage, ushort id, string? text)
    {
        if (text is null)
            return;
        Encoding old = CodePage == 65001 ? Encoding.UTF8 : CodePagesEncodingProvider.Instance.GetEncoding(CodePage)!;
        Stream(storage, $"__substg1.0_{id:X4}{(Unicode ? "001F" : "001E")}", (Unicode ? Encoding.Unicode : old).GetBytes(text));
    }

    private static void Short(MemoryStream table, ushort type, ushort id, long value)
    {
        Span<byte> entry = stackalloc byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(entry, type);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], id);
        BinaryPrimitives.WriteInt64LittleEndian(entry[8..], value);
        table.Write(entry);
    }

    private static IStorage Storage(IStorage parent, string name)
    {
        parent.CreateStorage(name, Create | ReadWriteAlone, 0, 0, out IStorage storage);
        return storage;
    }

    private static void Stream(IStorage storage, string name, byte[] content)
    {
        storage.CreateStream(name, Create | ReadWriteAlone, 0, 0, out IStream stream);
        stream.Write(content, content.Length, IntPtr.Zero);
        Marshal.FinalReleaseComObject(stream);
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int StgCreateDocfile(string name, uint mode, uint reserved, out IStorage storage);

    // Only what is used here, but in the order Windows has them.
    [ComImport, Guid("0000000b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint reserved1, uint reserved2, out IStream stream);

        void OpenStream();

        void CreateStorage([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint reserved1, uint reserved2, out IStorage storage);

        void OpenStorage();

        void CopyTo();

        void MoveElementTo();

        void Commit(uint flags);
    }
}

using System.Buffers.Binary;
using System.IO.Compression;

namespace LeakFindr.Mail;

/// <summary>What a mailbox file is and how much is in it: numbers only, nothing from the mail.</summary>
/// <param name="WithContent">Messages whose content is where the file says it is.</param>
/// <param name="Tried">Messages whose content was opened, spread over the whole file.</param>
/// <param name="Recognized">Those of them that begin as a message should.</param>
internal sealed record MailboxCounts(
    int Version, int Encoding, int Folders, int SearchFolders, int Messages, int WithContent, int Tried, int Recognized);

/// <summary>
/// The file in which Outlook keeps a whole mailbox. Microsoft describes the .pst kind (MS-PST). The .ost kind of Outlook
/// 2013 and later has larger pages and compressed content, which only others have described (libpff). Read-only.
/// </summary>
/// <remarks>
/// It holds mail from strangers, so every number is checked before use. It can be many gigabytes, so it is never loaded whole.
/// </remarks>
internal sealed class MailboxFile
{
    private const int LargePages = 36;
    private const int HeaderSize = 564;
    private const int MaxTried = 200;
    private const byte NodePage = 0x81;
    private const byte BlockPage = 0x80;

    private readonly Stream _file;
    private readonly int _version;
    private readonly int _encoding;
    private readonly long _nodes;
    private readonly long _blocks;

    /// <exception cref="MailFileException">It is not a mailbox file, or not of a kind that can be read.</exception>
    public MailboxFile(Stream file)
    {
        _file = file;
        if (file.Length < HeaderSize)
            throw NotAMailbox();
        byte[] header = ReadAt(0, HeaderSize);
        // "!BDN", then "SM" for a .pst or "SO" for an .ost.
        if (!header.AsSpan(0, 4).SequenceEqual("!BDN"u8) || header[8] != 'S' || header[9] is not ((byte)'M' or (byte)'O'))
            throw NotAMailbox();
        _version = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(10));
        if (_version is 14 or 15)
            throw new MailFileException("This file is in the format from before Outlook 2003, which cannot be read.");
        if (_version is not (23 or LargePages))
            throw new MailFileException($"This file is in a format that is not known (number {_version}).");
        _encoding = header[513];
        _nodes = Int64(header, 224);
        _blocks = Int64(header, 240);
    }

    private bool HasLargePages => _version == LargePages;

    public MailboxCounts Count(CancellationToken stop = default)
    {
        int folders = 0, searchFolders = 0;
        var messages = new List<ulong>();
        Walk(_nodes, NodePage, 32, stop, entry =>
        {
            // The low five bits of a node's number say what it is.
            switch (BinaryPrimitives.ReadUInt32LittleEndian(entry) & 0x1F)
            {
                case 2:
                    folders++;
                    break;
                case 3:
                    searchFolders++;
                    break;
                case 4:
                    messages.Add(BlockId(entry[8..]));
                    break;
            }
        });
        var blocks = new Dictionary<ulong, (long At, int Size)>();
        Walk(_blocks, BlockPage, 24, stop, entry =>
            blocks[BlockId(entry)] = (Int64(entry, 8), BinaryPrimitives.ReadUInt16LittleEndian(entry[16..])));

        ulong[] found = [.. messages.Where(blocks.ContainsKey)];
        // Bit 2 marks a list of further blocks, which begins differently.
        ulong[] direct = [.. found.Where(id => (id & 2) == 0)];
        var starts = new List<int>();
        int step = Math.Max(1, (direct.Length + MaxTried - 1) / MaxTried);
        for (int i = 0; i < direct.Length; i += step)
        {
            stop.ThrowIfCancellationRequested();
            starts.Add(StartOf(blocks[direct[i]]));
        }
        return new MailboxCounts(_version, _encoding, folders, searchFolders, messages.Count, found.Length, starts.Count, Recognized(starts));
    }

    /// <summary>
    /// A message begins with a list of its properties, marked EC BC. The usual encoding (1) replaces each byte with a fixed
    /// other one, so there the mark is unknown here but must be the same everywhere.
    /// </summary>
    private int Recognized(List<int> starts)
    {
        int plain = starts.Count(s => s == 0xECBC);
        return _encoding == 1 && plain == 0 && starts.Count > 1
            ? starts.Where(s => s >= 0).GroupBy(s => s).Select(g => g.Count()).Where(n => n > 1).DefaultIfEmpty().Max()
            : plain;
    }

    /// <returns>The two bytes that mark the kind of content, or -1 when it cannot be read.</returns>
    private int StartOf((long At, int Size) block)
    {
        if (block.Size < 4)
            return -1;
        byte[] content = ReadAt(block.At, block.Size);
        if (HasLargePages && content[0] == 0x78)
        {
            byte[] start = new byte[4];
            try
            {
                using var inflated = new ZLibStream(new MemoryStream(content), CompressionMode.Decompress);
                inflated.ReadExactly(start);
                content = start;
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
            {
                // Not compressed after all: judged as it is.
            }
        }
        return content[2] << 8 | content[3];
    }

    private delegate void Visit(ReadOnlySpan<byte> entry);

    /// <summary>Goes through one of the file's two indexes: a tree of pages, with the entries in the lowest ones.</summary>
    private void Walk(long root, byte kind, int leafSize, CancellationToken stop, Visit visit)
    {
        int pageSize = HasLargePages ? 4096 : 512;
        int about = HasLargePages ? 4056 : 488;
        int trailer = HasLargePages ? 4072 : 496;
        var seen = new HashSet<long>();
        var open = new Stack<(long At, int Level)>([(root, -1)]);
        while (open.TryPop(out (long At, int Level) next))
        {
            stop.ThrowIfCancellationRequested();
            if (!seen.Add(next.At))
                throw Damaged();
            byte[] page = ReadAt(next.At, pageSize);
            int count = HasLargePages ? BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(about)) : page[about];
            int size = page[about + (HasLargePages ? 4 : 2)];
            int level = page[about + (HasLargePages ? 5 : 3)];
            if (page[trailer] != kind || page[trailer + 1] != kind || (next.Level >= 0 && level != next.Level)
                || size < (level == 0 ? leafSize : 24) || count * size > about)
                throw Damaged();
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> entry = page.AsSpan(i * size, size);
                if (level == 0)
                    visit(entry);
                else
                    open.Push((Int64(entry, 16), level - 1));
            }
        }
    }

    private byte[] ReadAt(long at, int size)
    {
        if (at < 0 || at > _file.Length - size)
            throw Damaged();
        byte[] content = new byte[size];
        _file.Position = at;
        _file.ReadExactly(content);
        return content;
    }

    // The lowest bit is for Outlook's own use, and can differ between the two indexes.
    private static ulong BlockId(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt64LittleEndian(bytes) & ~1UL;

    private static long Int64(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt64LittleEndian(bytes[at..]);

    private static MailFileException NotAMailbox() => new("This is not an Outlook mailbox file.");

    private static MailFileException Damaged() => new("The file's index is damaged, or laid out in a way that is not known.");
}

using System.Buffers.Binary;
using System.IO.Compression;

namespace LeakFindr.Mail;

/// <summary>What a mailbox file is and how much is in it: numbers only, nothing from the mail.</summary>
/// <param name="WithContent">Messages whose content is where the file says it is.</param>
/// <param name="Tried">Messages whose content was opened, spread over the whole file.</param>
/// <param name="Recognized">Those of them that begin as a message should.</param>
internal sealed record MailboxCounts(int Version, int Folders, int SearchFolders, int Messages, int WithContent, int Tried, int Recognized);

/// <summary>
/// The file in which Outlook keeps a whole mailbox. Microsoft describes the .pst kind (MS-PST). The .ost kind of Outlook
/// 2013 and later has larger pages and compressed content, which only others have described (libpff). Read-only.
/// </summary>
/// <remarks>
/// It holds mail from strangers, so every number is checked before use. It can be many gigabytes, so it is never loaded
/// whole. Messages can be read from several threads at once.
/// </remarks>
internal sealed class MailboxFile
{
    private const int LargePages = 36;
    private const int HeaderSize = 564;
    private const int MaxTried = 200;
    private const int MaxBelow = 100_000;
    private const int MaxFolderDepth = 100;
    private const byte NodePage = 0x81;
    private const byte BlockPage = 0x80;

    /// <summary>
    /// Mail nobody is waiting for, and one's own. By name, in English: Outlook does not mark them in one way for all accounts.
    /// </summary>
    private static readonly HashSet<string> LeftOut = new(StringComparer.OrdinalIgnoreCase)
    {
        "Deleted Items", "Deleted Messages", "Trash", "Bin", "Recoverable Items", "Deletions", "Purges",
        "Junk Email", "Junk E-mail", "Junk", "Spam", "Bulk Mail",
        "Sent Items", "Sent Mail", "Sent Messages", "Sent", "Drafts", "Outbox",
    };

    private readonly Stream _file;
    private readonly int _version;
    private readonly Dictionary<ulong, (long At, int Size)> _blocks = [];
    private readonly Dictionary<uint, Node> _folders = [];
    private readonly List<Node> _messages = [];
    private readonly int _searchFolders;

    /// <summary>Reads the file's two indexes.</summary>
    /// <exception cref="MailFileException">It is not a mailbox file, or not of a kind that can be read.</exception>
    public MailboxFile(Stream file, CancellationToken stop = default)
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
        if (header[513] != 0)
            throw new MailFileException($"This file is encoded (kind {header[513]}), which cannot be read yet.");

        int searchFolders = 0;
        Walk(Int64(header, 224), NodePage, 32, stop, entry =>
        {
            uint id = UInt32(entry, 0);
            var node = new Node(BlockId(entry[8..]), BlockId(entry[16..]), UInt32(entry, 24));
            // The low five bits of a node's number say what it is.
            switch (id & 0x1F)
            {
                case 2:
                    _folders[id] = node;
                    break;
                case 3:
                    searchFolders++;
                    break;
                case 4:
                    _messages.Add(node);
                    break;
            }
        });
        _searchFolders = searchFolders;
        Walk(Int64(header, 240), BlockPage, 24, stop, entry =>
            _blocks[BlockId(entry)] = (Int64(entry, 8), BinaryPrimitives.ReadUInt16LittleEndian(entry[16..])));
    }

    /// <summary>Its content, and the nodes below it. Zero is none.</summary>
    internal readonly record struct Node(ulong Data, ulong Sub, uint Parent);

    internal bool HasLargePages => _version == LargePages;

    /// <summary>The messages in the folders that count.</summary>
    /// <param name="leftOut">How many are in the others.</param>
    public List<Node> Messages(out int leftOut)
    {
        var counts = new Dictionary<uint, bool>();
        List<Node> found = [.. _messages.Where(m => Counts(m.Parent))];
        leftOut = _messages.Count - found.Count;
        return found;

        bool Counts(uint folder)
        {
            if (!counts.TryGetValue(folder, out bool result))
                counts[folder] = result = IsRead(folder);
            return result;
        }
    }

    /// <returns>Null for what is no mail, such as an appointment or a contact.</returns>
    /// <exception cref="MailFileException">It is damaged.</exception>
    public MailMessage? Read(Node message)
    {
        const ushort kind = 0x001A;
        var properties = new MailboxProperties(this, message);
        return properties.Text(kind) is { } text && !text.StartsWith("IPM.Note", StringComparison.OrdinalIgnoreCase)
            ? null
            : properties.ToMessage(properties.Recipients());
    }

    public MailboxCounts Count(CancellationToken stop = default)
    {
        Node[] found = [.. _messages.Where(m => _blocks.ContainsKey(m.Data))];
        int tried = 0, recognized = 0;
        int step = Math.Max(1, (found.Length + MaxTried - 1) / MaxTried);
        for (int i = 0; i < found.Length; i += step)
        {
            stop.ThrowIfCancellationRequested();
            tried++;
            try
            {
                _ = new MailboxProperties(this, found[i]);
                recognized++;
            }
            catch (MailFileException)
            {
                // Counted as not recognized.
            }
        }
        return new MailboxCounts(_version, _folders.Count, _searchFolders, _messages.Count, found.Length, tried, recognized);
    }

    /// <summary>Content, in the blocks it is stored in. Long content is a list of blocks, or a list of such lists.</summary>
    /// <param name="limit">Stops after this many bytes.</param>
    internal List<byte[]> Blocks(ulong id, int limit)
    {
        var blocks = new List<byte[]>();
        int left = limit;
        Add(id, 3);
        return blocks;

        void Add(ulong block, int level)
        {
            byte[] content = Block(block);
            if (!IsList(block))
            {
                // An empty one counts too, or a list of them could go on for ages.
                left -= Math.Max(content.Length, 64);
                blocks.Add(content);
                return;
            }
            if (content.Length < 8 || content[0] != 1 || content[1] is 0 or > 2 || content[1] >= level)
                throw Damaged();
            int count = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(2));
            if (8 + 8 * count > content.Length)
                throw Damaged();
            left -= 64;
            for (int i = 0; i < count && left > 0; i++)
                Add(BlockId(content.AsSpan(8 + 8 * i)), content[1]);
        }
    }

    /// <summary>The nodes that belong to a message, by number.</summary>
    internal Dictionary<uint, Node> Below(ulong id)
    {
        var found = new Dictionary<uint, Node>();
        int seen = 0;
        if (id != 0)
            Add(id, 2);
        return found;

        void Add(ulong block, int above)
        {
            byte[] content = Block(block);
            if (content.Length < 8 || content[0] != 2 || content[1] >= above)
                throw Damaged();
            int level = content[1], size = level == 0 ? 24 : 16, count = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(2));
            if (8 + size * count > content.Length)
                throw Damaged();
            for (int i = 0; i < count; i++)
            {
                if (++seen > MaxBelow)
                    throw Damaged();
                ReadOnlySpan<byte> entry = content.AsSpan(8 + size * i, size);
                if (level == 0)
                    found.TryAdd(UInt32(entry, 0), new Node(BlockId(entry[8..]), BlockId(entry[16..]), 0));
                else
                    Add(BlockId(entry[8..]), level);
            }
        }
    }

    internal static MailFileException Damaged() => new("The mailbox file is damaged, or laid out in a way that is not known.");

    /// <summary>A folder that is still there, and neither it nor one it is in is left out.</summary>
    private bool IsRead(uint id)
    {
        const ushort name = 0x3001;
        for (int depth = 0; depth < MaxFolderDepth; depth++)
        {
            // Without a folder it was deleted.
            if (!_folders.TryGetValue(id, out Node folder))
                return false;
            try
            {
                if (LeftOut.Contains(new MailboxProperties(this, folder).Text(name)?.Trim() ?? ""))
                    return false;
            }
            catch (MailFileException)
            {
                // Its name cannot be read, but its messages may be.
            }
            // The topmost folder is in itself.
            if (folder.Parent == id || folder.Parent == 0)
                return true;
            id = folder.Parent;
        }
        return false;
    }

    private byte[] Block(ulong id)
    {
        if (!_blocks.TryGetValue(id, out (long At, int Size) block))
            throw Damaged();
        if (!HasLargePages)
            return ReadAt(block.At, block.Size);

        // The last 24 bytes say how large the content was before it was compressed. They end on a multiple of 512.
        const int about = 24;
        int whole = (block.Size + about + 511) / 512 * 512;
        byte[] content = ReadAt(block.At, whole);
        ReadOnlySpan<byte> trailer = content.AsSpan(whole - about);
        int stored = BinaryPrimitives.ReadUInt16LittleEndian(trailer), size = BinaryPrimitives.ReadUInt16LittleEndian(trailer[18..]);
        if (stored != block.Size || size == 0 || size == stored)
            return content[..block.Size];
        byte[] inflated = new byte[size];
        try
        {
            using var packed = new ZLibStream(new MemoryStream(content, 0, block.Size), CompressionMode.Decompress);
            packed.ReadExactly(inflated);
        }
        // Nothing is read from the disk here: any of these means that the content is not what it says.
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            throw Damaged();
        }
        return inflated;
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
        lock (_file)
        {
            _file.Position = at;
            _file.ReadExactly(content);
        }
        return content;
    }

    private static bool IsList(ulong id) => (id & 2) != 0;

    // The lowest bit is for Outlook's own use, and can differ between the two indexes.
    private static ulong BlockId(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt64LittleEndian(bytes) & ~1UL;

    private static uint UInt32(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);

    private static long Int64(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt64LittleEndian(bytes[at..]);

    private static MailFileException NotAMailbox() => new("This is not an Outlook mailbox file.");
}

using System.Buffers.Binary;

namespace LeakFindr.Mail;

/// <summary>
/// The small pieces a message is made of inside a mailbox file: a heap of items, with sorted lists in it (MS-PST 2.3). Every
/// number in it is checked before use.
/// </summary>
internal sealed class MailboxHeap
{
    public const byte PropertyList = 0xBC;
    public const byte Table = 0x7C;

    private const int MaxRecords = 100_000;

    private readonly IReadOnlyList<byte[]> _blocks;
    private readonly bool _largePages;

    /// <param name="blocks">Its content, block by block: items are found by block.</param>
    /// <param name="largePages">The newer kind of file has larger blocks, and so more items in each.</param>
    public MailboxHeap(IReadOnlyList<byte[]> blocks, byte kind, bool largePages)
    {
        _blocks = blocks;
        _largePages = largePages;
        if (blocks.Count == 0 || blocks[0].Length < 12 || blocks[0][2] != 0xEC || blocks[0][3] != kind)
            throw MailboxFile.Damaged();
        Root = BinaryPrimitives.ReadUInt32LittleEndian(blocks[0].AsSpan(4));
    }

    public uint Root { get; }

    /// <summary>Whether a number points into the heap. If not, it is the number of a node below the message.</summary>
    public static bool IsHere(uint id) => (id & 0x1F) == 0;

    public ReadOnlyMemory<byte> Item(uint id)
    {
        int index = (int)(id >> 5) & (_largePages ? 0x3FFF : 0x7FF);
        int block = (int)(id >> (_largePages ? 19 : 16));
        if (!IsHere(id) || index == 0 || block >= _blocks.Count)
            throw MailboxFile.Damaged();
        byte[] content = _blocks[block];
        int map = UInt16(content, 0);
        if (index > UInt16(content, map))
            throw MailboxFile.Damaged();
        int from = UInt16(content, map + 4 + 2 * (index - 1)), to = UInt16(content, map + 4 + 2 * index);
        if (from > to || to > content.Length)
            throw MailboxFile.Damaged();
        return content.AsMemory(from, to - from);
    }

    /// <summary>The records of a sorted list: a key and a value each.</summary>
    public List<ReadOnlyMemory<byte>> Records(uint list, int keySize, int valueSize)
    {
        ReadOnlySpan<byte> header = Item(list).Span;
        if (header.Length < 8 || header[0] != 0xB5 || header[1] != keySize || header[2] != valueSize)
            throw MailboxFile.Damaged();
        var records = new List<ReadOnlyMemory<byte>>();
        var open = new Stack<(uint Id, int Level)>();
        int seen = 0;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) is not 0 and uint root)
            open.Push((root, header[3]));
        while (open.TryPop(out (uint Id, int Level) next))
        {
            ReadOnlyMemory<byte> item = Item(next.Id);
            int size = keySize + (next.Level == 0 ? valueSize : 4);
            for (int at = 0; at + size <= item.Length; at += size)
            {
                if (++seen > MaxRecords)
                    throw MailboxFile.Damaged();
                if (next.Level == 0)
                    records.Add(item.Slice(at, size));
                else
                    open.Push((BinaryPrimitives.ReadUInt32LittleEndian(item.Span[(at + keySize)..]), next.Level - 1));
            }
        }
        return records;
    }

    private static int UInt16(byte[] bytes, int at) =>
        at + 2 <= bytes.Length ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at)) : throw MailboxFile.Damaged();
}

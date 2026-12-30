using System.Buffers.Binary;

namespace LeakFindr.Mail;

/// <summary>The properties of a message or folder in a mailbox file. Long ones may be in a node of their own.</summary>
internal sealed class MailboxProperties : MessageProperties
{
    /// <summary>More than any text that is looked at. What comes after it is left out.</summary>
    private const int MaxLong = 4 * 1024 * 1024;

    private readonly MailboxFile _file;
    private readonly MailboxHeap _heap;
    private readonly Dictionary<uint, MailboxFile.Node> _below;
    private readonly Dictionary<(ushort Id, ushort Type), uint> _values = [];

    public MailboxProperties(MailboxFile file, MailboxFile.Node node)
    {
        _file = file;
        _heap = new MailboxHeap(file.Blocks(node.Data, MaxLong), MailboxHeap.PropertyList, file.HasLargePages);
        _below = file.Below(node.Sub);
        foreach (ReadOnlyMemory<byte> record in _heap.Records(_heap.Root, 2, 6))
            _values.TryAdd(
                (BinaryPrimitives.ReadUInt16LittleEndian(record.Span), BinaryPrimitives.ReadUInt16LittleEndian(record.Span[2..])),
                BinaryPrimitives.ReadUInt32LittleEndian(record.Span[4..]));
    }

    /// <summary>The addresses in the table of recipients, which is in a node below the message.</summary>
    public IEnumerable<string> Recipients()
    {
        const int recipientTable = 0x12;
        foreach ((uint id, MailboxFile.Node node) in _below)
        {
            if ((id & 0x1F) == recipientTable)
                return Addresses(node);
        }
        return [];
    }

    protected override long? Short(ushort id, ushort type)
    {
        if (!_values.TryGetValue((id, type), out uint value))
            return null;
        if (type != Time)
            return value;
        // Eight bytes do not fit, so they are in the heap.
        ReadOnlyMemory<byte> time = _heap.Item(value);
        return time.Length == 8 ? BinaryPrimitives.ReadInt64LittleEndian(time.Span) : null;
    }

    protected override byte[]? Long(ushort id, ushort type) =>
        _values.TryGetValue((id, type), out uint value) ? Value(_file, _heap, _below, value) : null;

    private static byte[] Value(MailboxFile file, MailboxHeap heap, Dictionary<uint, MailboxFile.Node> below, uint value)
    {
        if (value == 0)
            return [];
        if (MailboxHeap.IsHere(value))
            return heap.Item(value).ToArray();
        return below.TryGetValue(value, out MailboxFile.Node node) ? [.. file.Blocks(node.Data, MaxLong).SelectMany(b => b)] : throw MailboxFile.Damaged();
    }

    private List<string> Addresses(MailboxFile.Node node)
    {
        var heap = new MailboxHeap(_file.Blocks(node.Data, MaxLong), MailboxHeap.Table, _file.HasLargePages);
        Dictionary<uint, MailboxFile.Node> below = _file.Below(node.Sub);
        ReadOnlySpan<byte> table = heap.Item(heap.Root).Span;
        if (table.Length < 22 || table[0] != MailboxHeap.Table || table.Length < 22 + 8 * table[1])
            throw MailboxFile.Damaged();
        int present = BinaryPrimitives.ReadUInt16LittleEndian(table[6..]), rowSize = BinaryPrimitives.ReadUInt16LittleEndian(table[8..]);
        uint index = BinaryPrimitives.ReadUInt32LittleEndian(table[10..]), rows = BinaryPrimitives.ReadUInt32LittleEndian(table[14..]);
        var columns = new Dictionary<uint, (int At, int Bit)>();
        for (int i = 0; i < table[1]; i++)
        {
            ReadOnlySpan<byte> column = table[(22 + 8 * i)..];
            columns[BinaryPrimitives.ReadUInt32LittleEndian(column)] = (BinaryPrimitives.ReadUInt16LittleEndian(column[4..]), column[7]);
        }
        if (rows == 0)
            return [];
        IReadOnlyList<byte[]> matrix = MailboxHeap.IsHere(rows) ? [heap.Item(rows).ToArray()]
            : below.TryGetValue(rows, out MailboxFile.Node content) ? _file.Blocks(content.Data, MaxLong) : throw MailboxFile.Damaged();
        if (rowSize == 0 || matrix.Count == 0 || matrix[0].Length < rowSize)
            throw MailboxFile.Damaged();

        // Every block begins with a new row; what is left at its end is unused.
        int perBlock = matrix[0].Length / rowSize;
        var found = new List<string>();
        foreach (ReadOnlyMemory<byte> record in heap.Records(index, 4, 4).Take(MaxRecipients))
        {
            uint row = BinaryPrimitives.ReadUInt32LittleEndian(record.Span[4..]);
            if (row / perBlock >= matrix.Count || (row % perBlock + 1) * rowSize > matrix[(int)(row / perBlock)].Length)
                throw MailboxFile.Damaged();
            byte[] cells = matrix[(int)(row / perBlock)].AsSpan((int)(row % perBlock) * rowSize, rowSize).ToArray();
            found.Add(Cell(cells, RecipientMailAddress) ?? Cell(cells, RecipientAddress) ?? "");
        }
        return found;

        string? Cell(byte[] cells, ushort id)
        {
            if (!columns.TryGetValue((uint)id << 16 | UnicodeText, out (int At, int Bit) column))
                return null;
            int exists = present + column.Bit / 8;
            if (exists >= cells.Length || column.At + 4 > cells.Length)
                throw MailboxFile.Damaged();
            if ((cells[exists] & (1 << (7 - column.Bit % 8))) == 0)
                return null;
            string text = System.Text.Encoding.Unicode.GetString(
                Value(_file, heap, below, BinaryPrimitives.ReadUInt32LittleEndian(cells.AsSpan(column.At))));
            return text.Length > 0 ? text : null;
        }
    }
}

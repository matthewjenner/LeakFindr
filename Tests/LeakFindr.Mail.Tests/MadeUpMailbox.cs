using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LeakFindr.Mail.Tests;

/// <summary>
/// Writes made-up mailbox files, of the kind with small pages (23) and the kind with large ones and compression (36). It
/// follows the same description as the reader, so it shows that the reader is careful, not that the description is right:
/// only a real file, which Matt reads, can show that.
/// </summary>
internal sealed class MadeUpMailbox(int version = 36)
{
    public const uint Top = 0x122;

    private readonly List<(ulong Id, byte[] Content)> _blocks = [];
    private readonly List<(uint Id, ulong Data, ulong Sub, uint Parent)> _nodes = [(Top, 0, 0, Top)];
    private uint _next = 0x400;

    private bool Large => version == 36;

    /// <summary>Longer content is spread over blocks of this size.</summary>
    public int BlockSize { get; init; } = 2_000;

    public uint Folder(string name, uint parent = Top)
    {
        uint id = _next++ << 5 | 2;
        var heap = new Heap(this, 0xBC);
        _nodes.Add((id, heap.Properties([(0x3001, 0x001F, Encoding.Unicode.GetBytes(name))]), 0, parent));
        return id;
    }

    public void SearchFolder() => _nodes.Add((_next++ << 5 | 3, 0, 0, Top));

    public void Message(uint folder, string subject = "Your subscription renews soon", string body = "Your plan renews on January 1 for $15.49.",
        string? html = null, string id = "", string? headers = null, string kind = "IPM.Note", string? recipient = MadeUpMessage.Recipient)
    {
        var heap = new Heap(this, 0xBC);
        var below = new List<(uint Id, ulong Data, ulong Sub)>();
        var values = new List<(ushort, ushort, byte[])>
        {
            (0x001A, 0x001F, Encoding.Unicode.GetBytes(kind)),
            // How a mailbox file keeps "RE: ": a mark, and where the rest begins.
            (0x0037, 0x001F, Encoding.Unicode.GetBytes((char)1 + "" + (char)1 + subject)),
            (0x0042, 0x001F, Encoding.Unicode.GetBytes("Example Streaming")),
            (0x0E06, 0x0040, BitConverter.GetBytes(MadeUpMessage.Sent.ToFileTimeUtc())),
            (0x1000, 0x001F, Encoding.Unicode.GetBytes(body)),
            (0x1035, 0x001F, Encoding.Unicode.GetBytes(id)),
            (0x3FDE, 0x0003, BitConverter.GetBytes(65001)),
            (0x5D02, 0x001F, Encoding.Unicode.GetBytes(MadeUpMessage.Sender)),
        };
        if (headers is not null)
            values.Add((0x007D, 0x001F, Encoding.Unicode.GetBytes(headers)));
        if (html is not null)
            values.Add((0x1013, 0x0102, Encoding.UTF8.GetBytes(html)));
        ulong data = heap.Properties(values, below);
        if (recipient is not null)
            below.Add((0x692, Recipients(recipient), 0));
        _nodes.Add((_next++ << 5 | 4, data, Below(below), folder));
    }

    public byte[] Write()
    {
        int page = Large ? 4096 : 512;
        var file = new MemoryStream();
        file.Write(new byte[4096]);
        var places = new List<(ulong Id, long At, int Size)>();
        foreach ((ulong id, byte[] content) in _blocks)
        {
            byte[] stored = Large ? Compressed(content) : content;
            // Compressing short content can make it longer, and then it is kept as it is.
            if (stored.Length >= content.Length)
                stored = content;
            places.Add((id, file.Position, stored.Length));
            int unit = Large ? 512 : 64, about = Large ? 24 : 16;
            byte[] whole = new byte[(stored.Length + about + unit - 1) / unit * unit];
            stored.CopyTo(whole, 0);
            Span<byte> trailer = whole.AsSpan(whole.Length - about);
            BinaryPrimitives.WriteUInt16LittleEndian(trailer, (ushort)stored.Length);
            if (Large)
                BinaryPrimitives.WriteUInt16LittleEndian(trailer[18..], (ushort)content.Length);
            file.Write(whole);
        }
        file.Write(new byte[(page - file.Position % page) % page]);

        long nodes = Index(0x81, 32, [.. _nodes.OrderBy(n => n.Id).Select(n => Joined(U64(n.Id), U64(n.Data), U64(n.Sub), U32(n.Parent), U32(0)))]);
        // The lowest bit may differ between the two indexes.
        long blocks = Index(0x80, 24, [.. places.Select(p => Joined(U64(p.Id | 1), U64((ulong)p.At), U32((uint)p.Size), U32(0)))]);
        byte[] all = file.ToArray();
        "!BDN"u8.CopyTo(all);
        (Large ? "SO"u8 : "SM"u8).CopyTo(all.AsSpan(8));
        all[10] = (byte)version;
        BinaryPrimitives.WriteInt64LittleEndian(all.AsSpan(224), nodes);
        BinaryPrimitives.WriteInt64LittleEndian(all.AsSpan(240), blocks);
        return all;

        long Index(byte kind, int size, List<byte[]> entries)
        {
            int level = 0;
            while (true)
            {
                var above = new List<byte[]>();
                // An empty index is one empty page.
                foreach (byte[][] part in entries.Count > 0 ? entries.Chunk((Large ? 4056 : 488) / size) : [[]])
                {
                    above.Add(Joined(part.Length > 0 ? part[0][..8] : U64(0), U64(0), U64((ulong)file.Position)));
                    byte[] content = new byte[page];
                    Joined(part).CopyTo(content, 0);
                    int about = Large ? 4056 : 488;
                    content[about] = (byte)part.Length;
                    content[about + (Large ? 4 : 2)] = (byte)size;
                    content[about + (Large ? 5 : 3)] = (byte)level;
                    content[Large ? 4072 : 496] = content[Large ? 4073 : 497] = kind;
                    file.Write(content);
                }
                if (above.Count == 1)
                    return file.Position - page;
                (entries, size, level) = (above, 24, level + 1);
            }
        }
    }

    private ulong Block(byte[] content, bool list = false)
    {
        ulong id = (ulong)(_blocks.Count + 1) * 4 + (list ? 2u : 0);
        _blocks.Add((id, content));
        return id;
    }

    private ulong Data(IReadOnlyList<byte[]> blocks) => blocks.Count == 1
        ? Block(blocks[0])
        : Block(Joined([[1, 1, (byte)blocks.Count, (byte)(blocks.Count >> 8)], U32((uint)blocks.Sum(b => b.Length)), .. blocks.Select(b => U64(Block(b)))]), list: true);

    private ulong Below(List<(uint Id, ulong Data, ulong Sub)> nodes) => nodes.Count == 0 ? 0 : Block(
        Joined([[2, 0, (byte)nodes.Count, 0, 0, 0, 0, 0], .. nodes.OrderBy(n => n.Id).Select(n => Joined(U64(n.Id), U64(n.Data), U64(n.Sub)))]), list: true);

    /// <summary>A table with one row, whose only text is the address.</summary>
    private ulong Recipients(string address)
    {
        var heap = new Heap(this, 0x7C);
        byte[] row = Joined(U32(1), U32(0), U32(0), U32(heap.Add(Encoding.Unicode.GetBytes(address))), [0b1101_0000]);
        uint rows = heap.Add(row), records = heap.Add(Joined(U32(1), U32(0)));
        uint index = heap.Add(Joined([0xB5, 4, 4, 0], U32(records)));
        (uint Tag, byte At)[] columns = [(0x67F20003, 0), (0x67F30003, 4), (0x3003001F, 8), (0x39FE001F, 12)];
        return heap.Write(heap.Add(Joined([
            [0x7C, 4, 16, 0, 16, 0, 16, 0, 17, 0], U32(index), U32(rows), U32(0),
            .. columns.Select((c, i) => Joined(U32(c.Tag), [c.At, 0, 4, (byte)i]))])));
    }

    private static byte[] Compressed(byte[] content)
    {
        var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            zip.Write(content);
        return packed.ToArray();
    }

    private static byte[] U32(uint value) => BitConverter.GetBytes(value);

    private static byte[] U64(ulong value) => BitConverter.GetBytes(value);

    private static byte[] Joined(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    /// <summary>The small pieces of a message, spread over several blocks when there is much.</summary>
    private sealed class Heap(MadeUpMailbox file, byte kind)
    {
        private readonly List<List<byte[]>> _items = [[]];

        public uint Add(byte[] item)
        {
            if (_items[^1].Sum(i => i.Length) + item.Length > file.BlockSize - 200)
                _items.Add([]);
            _items[^1].Add(item);
            return (uint)_items[^1].Count << 5 | (uint)(_items.Count - 1) << (file.Large ? 19 : 16);
        }

        /// <param name="below">Takes what is too long for the heap.</param>
        public ulong Properties(List<(ushort Id, ushort Type, byte[] Value)> values, List<(uint, ulong, ulong)>? below = null)
        {
            var records = new List<byte[]>();
            foreach ((ushort id, ushort type, byte[] value) in values.OrderBy(v => v.Id))
            {
                byte[] stored = type == 3 ? value : U32(value.Length == 0 ? 0 : value.Length > file.BlockSize - 200 ? Long(value) : Add(value));
                records.Add(Joined(BitConverter.GetBytes(id), BitConverter.GetBytes(type), stored));
            }
            // Two levels, as when there are many.
            uint[] parts = [.. records.Chunk(3).Select(p => Add(Joined(p)))];
            uint top = Add(Joined([.. parts.Select((p, i) => Joined(records[3 * i][..2], U32(p)))]));
            return Write(Add(Joined([0xB5, 2, 6, 1], U32(top))));

            uint Long(byte[] value)
            {
                uint id = (uint)(below!.Count + 1) << 5 | 0x1F;
                below.Add((id, file.Data([.. value.Chunk(file.BlockSize)]), 0));
                return id;
            }
        }

        public ulong Write(uint root) => file.Data([.. _items.Select((items, i) =>
        {
            byte[] start = i == 0 ? Joined([0, 0, 0xEC, kind], U32(root), U32(0)) : [0, 0];
            var offsets = new List<ushort> { (ushort)start.Length };
            foreach (byte[] item in items)
                offsets.Add((ushort)(offsets[^1] + item.Length));
            int map = (offsets[^1] + 1) / 2 * 2;
            byte[] block = Joined([start, .. items, new byte[map - offsets[^1]], BitConverter.GetBytes((ushort)items.Count), [0, 0],
                .. offsets.Select(BitConverter.GetBytes)]);
            BinaryPrimitives.WriteUInt16LittleEndian(block, (ushort)map);
            return block;
        })]);
    }
}

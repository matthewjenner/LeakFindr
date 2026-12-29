using System.Buffers.Binary;
using System.Text;

namespace LeakFindr.Mail;

/// <summary>The file is damaged, or not a saved message. Says nothing about what is in it.</summary>
public sealed class MailFileException(string message) : Exception(message);

/// <summary>
/// The container a .msg file is: a small file system of storages (folders) and streams (files), as Microsoft's
/// MS-CFB describes it. Read-only.
/// </summary>
/// <remarks>
/// The file comes from strangers. Every number in it is checked before use, no loop runs longer than the file is
/// large, and nothing is reserved in memory that the file could not fill.
/// </remarks>
internal sealed class CompoundFile
{
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint LastSector = 0xFFFFFFFA;
    private const uint NoEntry = 0xFFFFFFFF;
    private const int SectorSize = 512;
    private const int SmallSectorSize = 64;
    private const int EntrySize = 128;
    private const int IndexInHeader = 109;

    private readonly byte[] _file;
    private readonly int _sectors;
    private readonly uint[] _next;
    private readonly uint[] _nextSmall;
    private readonly uint _smallLimit;
    private readonly byte[] _directory;
    private readonly byte[] _small;

    public CompoundFile(byte[] file)
    {
        _file = file;
        ReadOnlySpan<byte> header = file;
        if (file.Length < 2 * SectorSize || BinaryPrimitives.ReadUInt64BigEndian(header) != 0xD0CF11E0A1B11AE1)
            throw new MailFileException("This is not a saved Outlook message.");
        // Outlook writes version 3, with these sizes. Nothing else is expected, so nothing else is accepted.
        if (UInt16(header, 26) != 3 || UInt16(header, 30) != 9 || UInt16(header, 32) != 6)
            throw Damaged();
        _sectors = (file.Length + SectorSize - 1) / SectorSize - 1;
        _smallLimit = UInt32(header, 56);
        _next = ReadTable();
        _directory = ReadWholeChain(UInt32(header, 48));
        _nextSmall = Numbers(ReadWholeChain(UInt32(header, 60)));
        if (_directory.Length < EntrySize)
            throw Damaged();
        Root = EntryAt(0);
        _small = Root.Size == 0 ? [] : ReadChain(Root.Start, Root.Size, _next, SectorSize, ReadSector);
    }

    public Entry Root { get; }

    /// <summary>What is directly inside a storage, by name.</summary>
    public Dictionary<string, Entry> Children(Entry storage)
    {
        var found = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<uint>();
        var open = new Stack<uint>([storage.Child]);
        while (open.TryPop(out uint id))
        {
            if (id == NoEntry)
                continue;
            if (!seen.Add(id))
                throw Damaged();
            Entry entry = EntryAt(id);
            found.TryAdd(entry.Name, entry);
            open.Push(entry.Left);
            open.Push(entry.Right);
        }
        return found;
    }

    public byte[] Read(Entry stream) => stream.Size < _smallLimit
        ? ReadChain(stream.Start, stream.Size, _nextSmall, SmallSectorSize, ReadSmallSector)
        : ReadChain(stream.Start, stream.Size, _next, SectorSize, ReadSector);

    private Entry EntryAt(uint id)
    {
        if (id >= _directory.Length / EntrySize)
            throw Damaged();
        ReadOnlySpan<byte> entry = _directory.AsSpan((int)id * EntrySize, EntrySize);
        int nameLength = Math.Clamp(UInt16(entry, 64) - 2, 0, 62);
        return new Entry(
            Encoding.Unicode.GetString(entry[..nameLength]),
            UInt32(entry, 68),
            UInt32(entry, 72),
            UInt32(entry, 76),
            UInt32(entry, 116),
            UInt32(entry, 120));
    }

    /// <summary>The table that says which sector follows which. It is itself spread over sectors, listed in the header and then in a chain.</summary>
    private uint[] ReadTable()
    {
        ReadOnlySpan<byte> header = _file;
        uint count = UInt32(header, 44);
        if (count > _sectors)
            throw Damaged();
        var where = new List<uint>();
        for (int i = 0; i < IndexInHeader && where.Count < count; i++)
            where.Add(UInt32(header, 76 + 4 * i));
        uint more = UInt32(header, 68);
        while (where.Count < count)
        {
            uint[] list = Numbers(ReadSector(more));
            for (int i = 0; i < list.Length - 1 && where.Count < count; i++)
                where.Add(list[i]);
            more = list[^1];
        }
        var table = new List<uint>((int)count * SectorSize / 4);
        foreach (uint sector in where)
            table.AddRange(Numbers(ReadSector(sector)));
        return [.. table];
    }

    private byte[] ReadWholeChain(uint start)
    {
        var content = new List<byte>();
        for (uint sector = start; sector != EndOfChain; sector = Following(_next, sector))
        {
            if (content.Count / SectorSize >= _sectors)
                throw Damaged();
            content.AddRange(ReadSector(sector));
        }
        return [.. content];
    }

    private byte[] ReadChain(uint start, uint size, uint[] next, int sectorSize, Func<uint, ReadOnlySpan<byte>> read)
    {
        if (size > _file.Length)
            throw Damaged();
        byte[] content = new byte[size];
        uint sector = start;
        for (int done = 0; done < content.Length; done += sectorSize)
        {
            if (done > 0)
                sector = Following(next, sector);
            ReadOnlySpan<byte> part = read(sector);
            part[..Math.Min(part.Length, content.Length - done)].CopyTo(content.AsSpan(done));
        }
        return content;
    }

    private static uint Following(uint[] next, uint sector) => sector < next.Length ? next[sector] : throw Damaged();

    // The last sector of a file may be cut short.
    private ReadOnlySpan<byte> ReadSector(uint sector)
    {
        if (sector > LastSector || sector >= _sectors)
            throw Damaged();
        int from = ((int)sector + 1) * SectorSize;
        return _file.AsSpan(from, Math.Min(SectorSize, _file.Length - from));
    }

    private ReadOnlySpan<byte> ReadSmallSector(uint sector)
    {
        if (sector >= (_small.Length + SmallSectorSize - 1) / SmallSectorSize)
            throw Damaged();
        int from = (int)sector * SmallSectorSize;
        return _small.AsSpan(from, Math.Min(SmallSectorSize, _small.Length - from));
    }

    private static uint[] Numbers(ReadOnlySpan<byte> bytes)
    {
        uint[] numbers = new uint[bytes.Length / 4];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = UInt32(bytes, 4 * i);
        return numbers;
    }

    private static ushort UInt16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);

    private static uint UInt32(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);

    internal static MailFileException Damaged() => new("This message file is damaged.");

    /// <summary>A storage or a stream. Left and right are its neighbors in the storage it is in.</summary>
    internal sealed record Entry(string Name, uint Left, uint Right, uint Child, uint Start, uint Size);
}

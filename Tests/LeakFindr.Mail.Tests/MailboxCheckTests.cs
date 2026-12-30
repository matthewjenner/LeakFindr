using System.Buffers.Binary;
using System.IO.Compression;
using LeakFindr.Mail.Cli;

namespace LeakFindr.Mail.Tests;

/// <summary>
/// The check of Outlook's own files, on made-up ones. They are built from the same description as the reader, so they show
/// that it is careful, not that the description is right: only a real file, which Matt checks, can show that.
/// </summary>
public sealed class MailboxCheckTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LeakFindr.Mail.Tests").FullName;

    [Theory]
    [InlineData(23, 0)]
    [InlineData(23, 1)]
    [InlineData(36, 0)]
    [InlineData(36, 1)]
    public void FoldersAndMessagesAreCounted(int version, int encoding)
    {
        Save(MadeUpMessage.Recipient + ".ost",MadeUpMailbox(version, encoding));
        (int exit, string output) = Run(_folder);
        output.Should().Contain($"Format {version}, encoding {encoding}").And.Contain("Folders: 2. Search folders: 1.")
            .And.Contain("Messages: 3. With content: 3.").And.Contain("Content tried: 3. Recognized: 3.").And.Contain("looks readable");
        output.Should().Contain("File 1 (.ost").And.NotContain(MadeUpMessage.Recipient).And.NotContain(_folder);
        exit.Should().Be(0);
    }

    [Fact]
    public void ContentThatIsNotUnderstoodIsNotCalledReadable()
    {
        byte[] file = MadeUpMailbox(23, 0);
        file[ContentAt + 2] = 0;
        Save("a.pst", file);
        (int exit, string output) = Run(_folder);
        (exit, output.Contains("Recognized: 2.") && output.Contains("only partly readable")).Should().Be((1, true));
    }

    [Theory]
    [InlineData(23)]
    [InlineData(36)]
    public void ADamagedFileNeverCrashesOrHangs(int version)
    {
        byte[] good = MadeUpMailbox(version, 0);
        var random = new Random(7);
        for (int i = 0; i < 3_000; i++)
        {
            byte[] bad = i % 10 == 0 ? good[..random.Next(good.Length)] : [.. good];
            for (int n = 0; n < 4 && bad.Length > 0; n++)
                bad[random.Next(bad.Length)] = (byte)random.Next(256);
            try
            {
                new MailboxFile(new MemoryStream(bad)).Count(TestContext.Current.CancellationToken);
            }
            catch (MailFileException)
            {
            }
        }
    }

    [Fact]
    public void AnIndexThatRunsInACircleIsRefused()
    {
        byte[] file = MadeUpMailbox(23, 0);
        // The top page points at itself instead of the page below.
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(PagesAt + 16), PagesAt);
        FluentActions.Invoking(() => new MailboxFile(new MemoryStream(file)).Count()).Should().Throw<MailFileException>();
    }

    [Fact]
    public void OtherFilesAreExplained()
    {
        byte[] old = MadeUpMailbox(23, 0);
        old[10] = 14;
        Save("a.pst", old);
        Save("b.pst", new byte[5_000]);
        Save("c.pst", []);
        Save("d.txt", MadeUpMailbox(23, 0));
        (int exit, string output) = Run(_folder);
        exit.Should().Be(1);
        output.Should().Contain("before Outlook 2003").And.Contain("not an Outlook mailbox file").And.Contain("File 3").And.NotContain("File 4");
    }

    [Fact]
    public void AFileThatOutlookHasOpenIsLeftAlone()
    {
        string path = Save("a.ost", MadeUpMailbox(36, 0));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Run(_folder).Output.Should().Contain("Close Outlook");
        Run(_folder).Exit.Should().Be(0);
    }

    [Fact]
    public void NothingIsChanged()
    {
        byte[] content = MadeUpMailbox(36, 0);
        string path = Save("a.ost", content);
        DateTime before = File.GetLastWriteTimeUtc(path);
        Run(_folder).Exit.Should().Be(0);
        Directory.GetFiles(_folder).Should().Equal(path);
        File.ReadAllBytes(path).Should().Equal(content);
        File.GetLastWriteTimeUtc(path).Should().Be(before);
    }

    [Fact]
    public void ItRefusesInAClaudeSessionAndExplainsAWrongCall()
    {
        Save("a.ost", MadeUpMailbox(36, 0));
        var output = new StringWriter();
        MailCli.Check([_folder], output, (f, o) => MailboxCheck.Run(f, o, _ => "1")).Should().Be(1);
        output.ToString().Should().StartWith("error: Mail is not read in a Claude Code session.");
        Run("--shwo").Output.Should().StartWith("Usage:");
        Run(Path.Combine(_folder, "missing")).Output.Should().StartWith("error: There is no folder with that name.");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, byte[] content)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static (int Exit, string Output) Run(params string[] args)
    {
        var output = new StringWriter();
        int exit = MailCli.Check(args, output, (folder, o) => MailboxCheck.Run(folder, o, _ => null));
        return (exit, output.ToString());
    }

    private const int PagesAt = 4096;
    private const int ContentAt = 5 * 4096;

    /// <summary>Two folders, a search folder and three messages, with an index of two levels.</summary>
    private static byte[] MadeUpMailbox(int version, int encoding)
    {
        bool large = version == 36;
        byte[] file = new byte[6 * 4096];
        "!BDN"u8.CopyTo(file);
        (large ? "SO"u8 : "SM"u8).CopyTo(file.AsSpan(8));
        file[10] = (byte)version;
        file[513] = (byte)encoding;
        Number(224, PagesAt);
        Number(240, 3 * 4096);

        Page(PagesAt, 0x81, level: 1, size: 24, count: 1);
        Number(PagesAt + 16, 2 * 4096);
        uint[] nodes = [0x122, 0x8022, 0x4003, 0x200004, 0x200024, 0x200044];
        Page(2 * 4096, 0x81, level: 0, size: 32, count: nodes.Length);
        Page(3 * 4096, 0x80, level: 0, size: 24, count: 3);
        for (int i = 0; i < nodes.Length; i++)
        {
            Number(2 * 4096 + 32 * i, nodes[i]);
            if (i < 3)
                continue;
            int block = i - 3, at = ContentAt + 512 * block;
            Number(2 * 4096 + 32 * i + 8, 4 * (block + 1));
            byte[] content = new byte[100];
            (encoding == 0 ? new byte[] { 1, 0, 0xEC, 0xBC } : [9, 8, 7, 6]).CopyTo(content, 0);
            if (large)
                content = Compressed(content);
            content.CopyTo(file, at);
            // The lowest bit may differ between the two indexes.
            Number(3 * 4096 + 24 * block, 4 * (block + 1) + 1);
            Number(3 * 4096 + 24 * block + 8, at);
            file[3 * 4096 + 24 * block + 16] = (byte)content.Length;
        }
        return file;

        void Number(int at, long value) => BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(at), value);

        void Page(int at, byte kind, int level, int size, int count)
        {
            int about = at + (large ? 4056 : 488);
            file[about] = (byte)count;
            file[about + (large ? 4 : 2)] = (byte)size;
            file[about + (large ? 5 : 3)] = (byte)level;
            file[at + (large ? 4072 : 496)] = file[at + (large ? 4073 : 497)] = kind;
        }
    }

    private static byte[] Compressed(byte[] content)
    {
        var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            zip.Write(content);
        return packed.ToArray();
    }
}

using System.Diagnostics;
using LeakFindr.Mail.Cli;

namespace LeakFindr.Mail.Tests;

/// <summary>Outlook's own mailbox files, read where they are. All of them are made up: see <see cref="MadeUpMailbox"/>.</summary>
public sealed class MailboxTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LeakFindr.Mail.Tests").FullName;

    [Theory]
    [InlineData(23)]
    [InlineData(36)]
    public void AMessageIsReadWhole(int version)
    {
        var mailbox = new MadeUpMailbox(version);
        // Both too long for one block.
        string end = new string('x', 5_000) + " the end";
        mailbox.Message(mailbox.Folder("Inbox"), body: "", html: "<p>Renews for <b>$15.49</b></p>" + end, id: "<1@example.com>",
            headers: new MadeUpMessage().Headers + "X-Long: " + new string('y', 9_000) + "\r\n");
        MailMessage message = Read(mailbox).Messages.Should().ContainSingle().Subject;
        message.Subject.Should().Be("Your subscription renews soon");
        (message.SenderName, message.SenderAddress).Should().Be(("Example Streaming", MadeUpMessage.Sender));
        message.Recipients.Should().Equal(MadeUpMessage.Recipient);
        message.Date.Should().Be(new DateTimeOffset(MadeUpMessage.Sent));
        message.Text.Should().StartWith("Renews for $15.49").And.EndWith("the end");
        (message.CanUnsubscribe, message.SenderCheck, message.Id).Should().Be((true, SenderCheck.Passed, "<1@example.com>"));
    }

    [Theory]
    [InlineData(23)]
    [InlineData(36)]
    public void WithoutHeadersTheAddressesComeFromTheMailbox(int version)
    {
        var mailbox = new MadeUpMailbox(version);
        mailbox.Message(mailbox.Folder("Inbox"));
        MailMessage message = Read(mailbox).Messages.Should().ContainSingle().Subject;
        message.SenderAddress.Should().Be(MadeUpMessage.Sender);
        message.Recipients.Should().Equal(MadeUpMessage.Recipient);
        message.Text.Should().Be("Your plan renews on January 1 for $15.49.");
    }

    [Fact]
    public void DeletedJunkAndSentMailIsLeftOut()
    {
        var mailbox = new MadeUpMailbox();
        uint inbox = mailbox.Folder("Inbox");
        mailbox.Message(inbox, "in the inbox");
        mailbox.Message(mailbox.Folder("Shopping", inbox), "in a folder");
        mailbox.Message(mailbox.Folder("Old", mailbox.Folder("deleted items")), "deleted");
        mailbox.Message(mailbox.Folder("Junk Email"), "junk");
        mailbox.Message(mailbox.Folder("Sent Items"), "sent");
        mailbox.Message(0x9999 << 5 | 2, "in no folder");
        mailbox.Message(inbox, "an appointment", kind: "IPM.Appointment");
        MailFolderContent content = Read(mailbox);
        content.Messages.Select(m => m.Subject).Should().BeEquivalentTo("in the inbox", "in a folder");
        (content.LeftOut, content.Unreadable).Should().Be((4, 0));
    }

    [Fact]
    public void ACopyCountsOnceWithEveryoneItWentTo()
    {
        var one = new MadeUpMailbox();
        one.Message(one.Folder("Inbox"), id: "<1@example.com>");
        one.Message(one.Folder("All Mail"), id: "<1@example.com>");
        one.Message(one.Folder("Other"), id: "");
        one.Message(one.Folder("More"), id: "");
        var two = new MadeUpMailbox();
        two.Message(two.Folder("Inbox"), id: "<1@example.com>", recipient: "new.me@example.net");
        // Forged: it must not be taken for the real one, nor hide it.
        two.Message(two.Folder("More"), id: "<1@example.com>", headers: "Authentication-Results: mx; dmarc=fail\r\n");
        MailFolderContent content = Read(one, two);
        (content.Messages.Count, content.Repeated).Should().Be((4, 2));
        content.Messages[0].Recipients.Should().Equal(MadeUpMessage.Recipient, "new.me@example.net");
        content.Messages.Count(m => m.SenderCheck == SenderCheck.Failed).Should().Be(1);
    }

    [Fact]
    public void ALongTextKeepsItsBeginningAndItsSmallPrint()
    {
        var mailbox = new MadeUpMailbox();
        mailbox.Message(mailbox.Folder("Inbox"), body: "start " + new string('x', 90_000) + " unsubscribe");
        Read(mailbox).Messages[0].Text.Should().StartWith("start").And.EndWith("unsubscribe").And.HaveLength(22_001);
    }

    [Theory]
    [InlineData(23)]
    [InlineData(36)]
    public void ADamagedFileNeverCrashesOrHangs(int version)
    {
        var mailbox = new MadeUpMailbox(version) { BlockSize = 600 };
        for (int i = 0; i < 3; i++)
            mailbox.Message(mailbox.Folder("Inbox " + i), html: new string('h', 2_000), headers: new MadeUpMessage().Headers);
        byte[] good = mailbox.Write();
        var random = new Random(7);
        int read = 0;
        for (int i = 0; i < 4_000; i++)
        {
            byte[] bad = i % 10 == 0 ? good[..random.Next(good.Length)] : [.. good];
            for (int n = 0; n < 8 && bad.Length > 0; n++)
                bad[random.Next(bad.Length)] = (byte)random.Next(256);
            try
            {
                var file = new MailboxFile(new MemoryStream(bad), TestContext.Current.CancellationToken);
                foreach (MailboxFile.Node node in file.Messages(out _))
                {
                    file.Read(node);
                    read++;
                }
            }
            catch (MailFileException)
            {
            }
        }
        read.Should().BeGreaterThan(1_000, "or the damage would never get past the index");
    }

    [Fact]
    public void AWholeMailboxDoesNotTakeForever()
    {
        var mailbox = new MadeUpMailbox { BlockSize = 8_000 };
        uint inbox = mailbox.Folder("Inbox");
        string html = string.Concat(Enumerable.Repeat("<div style=\"x\">Your order, your account and your plan &amp; more</div>\n", 300));
        const int count = 4_000;
        for (int i = 0; i < count; i++)
            mailbox.Message(inbox, "Your order " + i, body: "", html: html, id: $"<{i}@example.com>", headers: new MadeUpMessage().Headers);
        byte[] file = mailbox.Write();
        File.WriteAllBytes(Path.Combine(_folder, "a.ost"), file);
        long started = Stopwatch.GetTimestamp();
        MailFolderContent content = Read();
        TimeSpan reading = Stopwatch.GetElapsedTime(started);
        Findings.From(content.Messages, MadeUpMessage.Recipient, new DateOnly(2026, 12, 29), TestContext.Current.CancellationToken);
        TimeSpan both = Stopwatch.GetElapsedTime(started);
        TestContext.Current.TestOutputHelper!.WriteLine($"{content.Messages.Count} messages: read in {reading.TotalSeconds:0.0} s, sorted in {(both - reading).TotalSeconds:0.0} s");
        content.Messages.Should().HaveCount(count);
        both.Should().BeLessThan(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void WhatOutlookHasOpenIsLeftAloneAndExplained()
    {
        string path = Save("a.ost", new MadeUpMailbox());
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            FluentActions.Invoking(() => Read()).Should().Throw<MailFileException>().WithMessage("*Close Outlook*");
            Check().Output.Should().Contain("Close Outlook");
        }
        Read().Messages.Should().BeEmpty();
        FluentActions.Invoking(() => ReadPlaces(Path.Combine(_folder, "gone.ost"))).Should().Throw<MailFileException>();
    }

    [Theory]
    [InlineData(23)]
    [InlineData(36)]
    public void TheCheckCountsWithoutNamingAnything(int version)
    {
        var mailbox = new MadeUpMailbox(version);
        mailbox.SearchFolder();
        for (int i = 0; i < 40; i++)
            mailbox.Message(mailbox.Folder("Private " + i));
        string path = Save(MadeUpMessage.Recipient + ".ost", mailbox);
        byte[] before = File.ReadAllBytes(path);
        DateTime changed = File.GetLastWriteTimeUtc(path);
        (int exit, string output) = Check();
        output.Should().Contain("Format " + version).And.Contain("Folders: 41. Search folders: 1.").And.Contain("Messages: 40. With content: 40.")
            .And.Contain("Content tried: 40. Recognized: 40.").And.Contain("looks readable");
        output.Should().Contain("File 1 (.ost)").And.NotContain(MadeUpMessage.Recipient).And.NotContain("Private").And.NotContain(_folder);
        exit.Should().Be(0);
        File.ReadAllBytes(path).Should().Equal(before);
        File.GetLastWriteTimeUtc(path).Should().Be(changed);
    }

    [Fact]
    public void OtherFilesAreExplained()
    {
        byte[] old = new MadeUpMailbox(23).Write(), encoded = new MadeUpMailbox(23).Write();
        old[10] = 14;
        encoded[513] = 1;
        File.WriteAllBytes(Path.Combine(_folder, "a.pst"), old);
        File.WriteAllBytes(Path.Combine(_folder, "b.pst"), new byte[5_000]);
        File.WriteAllBytes(Path.Combine(_folder, "c.pst"), []);
        File.WriteAllBytes(Path.Combine(_folder, "d.pst"), encoded);
        File.WriteAllBytes(Path.Combine(_folder, "e.txt"), old);
        (int exit, string output) = Check();
        exit.Should().Be(1);
        output.Should().Contain("before Outlook 2003").And.Contain("not an Outlook mailbox file").And.Contain("encoded (kind 1)")
            .And.Contain("File 4").And.NotContain("File 5");
    }

    [Fact]
    public void ItRefusesInAClaudeSessionAndExplainsAWrongCall()
    {
        string path = Save("a.ost", new MadeUpMailbox());
        var output = new StringWriter();
        MailCli.Check([_folder], output, (f, o) => MailboxCheck.Run(f, o, _ => "1")).Should().Be(1);
        output.ToString().Should().StartWith("error: Mail is not read in a Claude Code session.");
        FluentActions.Invoking(() => MailFolder.Read([path], _ => "1", CancellationToken.None)).Should().Throw<MailFileException>().WithMessage("*Claude*");
        Check("--shwo").Output.Should().StartWith("Usage:");
        Check(Path.Combine(_folder, "missing")).Output.Should().StartWith("error: There is no folder with that name.");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, MadeUpMailbox mailbox)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, mailbox.Write());
        return path;
    }

    private MailFolderContent Read(params MadeUpMailbox[] mailboxes)
    {
        for (int i = 0; i < mailboxes.Length; i++)
            Save(i + ".ost", mailboxes[i]);
        return ReadPlaces(_folder);
    }

    private static MailFolderContent ReadPlaces(params string[] places) => MailFolder.Read(places, _ => null, TestContext.Current.CancellationToken);

    private (int Exit, string Output) Check(params string[] args)
    {
        var output = new StringWriter();
        int exit = MailCli.Check(args.Length > 0 ? args : [_folder], output, (folder, o) => MailboxCheck.Run(folder, o, _ => null));
        return (exit, output.ToString());
    }
}

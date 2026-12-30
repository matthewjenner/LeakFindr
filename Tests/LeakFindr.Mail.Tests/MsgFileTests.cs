using System.Diagnostics;
using System.Text;

namespace LeakFindr.Mail.Tests;

public sealed class MsgFileTests
{
    [Fact]
    public void AMessageIsRead()
    {
        MailMessage message = MsgFile.Read(new MadeUpMessage().Write());
        message.Should().BeEquivalentTo(new MailMessage(
            "Example Streaming",
            MadeUpMessage.Sender,
            [MadeUpMessage.Recipient],
            new DateTimeOffset(MadeUpMessage.Sent),
            "Your subscription renews soon",
            "Your plan renews on January 1 for $15.49.",
            HasHeaders: true,
            CanUnsubscribe: true,
            IsBulk: true,
            SenderCheck.Passed,
            UnsubscribeBy: UnsubscribeBy.Page));
    }

    [Theory]
    [InlineData("<https://a.example.com/u>", UnsubscribeBy.OneClick)]
    [InlineData("<mailto:u@example.com>,\r\n <https://a.example.com/\r\n\tu?id=1>", UnsubscribeBy.OneClick)]
    [InlineData("<http://a.example.com/u>", UnsubscribeBy.Page)]
    [InlineData("<mailto:u@example.com?subject=stop>", UnsubscribeBy.Mail)]
    // Nothing but a website: no file, no number or name in the home network, nobody's password.
    [InlineData("<file:///c:/x>, <https://127.0.0.1/u>, <https://[::1]/u>, <https://example/u>, <https://me@a.example.com/u>, <nonsense>", UnsubscribeBy.None)]
    [InlineData("https://a.example.com/u", UnsubscribeBy.None)]
    [InlineData("", UnsubscribeBy.None)]
    public void TheWayToUnsubscribeIsRead(string header, UnsubscribeBy expected)
    {
        const string post = "List-Unsubscribe-Post: List-Unsubscribe=One-Click\r\n";
        const string signed = "DKIM-Signature: v=1; a=rsa-sha256; d=example.com; s=x;\r\n\th=From:To:List-Unsubscribe:\r\n\t List-Unsubscribe-Post; b=abc=\r\n";
        const string passed = "Authentication-Results: mx.example.net; dkim=pass header.i=@example.com; dmarc=pass\r\n" + signed;
        header = "List-Unsubscribe: " + header + "\r\n";
        By(passed + post + header).Should().Be(expected);
        By(passed.Replace("header.i=@", "header.d=") + post + header).Should().Be(expected);

        UnsubscribeBy otherwise = expected == UnsubscribeBy.OneClick ? UnsubscribeBy.Page : expected;
        By(passed + header).Should().Be(otherwise, "the sender does not say that one click is enough");
        By(signed + post + header).Should().Be(otherwise, "nobody checked who the sender is");
        By(passed.Replace("dkim=pass", "dkim=fail") + post + header).Should().Be(otherwise, "the signature is not valid");
        By(passed.Replace("@example.com", "@example.org") + post + header).Should().Be(otherwise, "another signature is valid");
        By(passed.Replace("List-Unsubscribe-Post;", "Date;") + post + header).Should().Be(otherwise, "it does not cover both headers");
        By("List-Unsubscribe-Post: List-Unsubscribe=One-Click\r\n" + passed + post + header).Should().Be(otherwise, "one was added on the way");

        static UnsubscribeBy By(string headers) => MsgFile.Read(new MadeUpMessage { Headers = headers }.Write()).UnsubscribeBy;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(4_095)]
    [InlineData(4_096)]
    [InlineData(150_000)]
    public void TextOfEveryLengthIsRead(int length)
    {
        // Short and long streams are kept in different ways.
        string body = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i % 26)));
        MsgFile.Read(new MadeUpMessage { Body = body }.Write()).Text.Should().Be(body);
    }

    [Fact]
    public void AVeryLargeAttachmentDoesNotGetInTheWay()
    {
        // Above about 7 MB the file needs a longer table of contents.
        MailMessage message = MsgFile.Read(new MadeUpMessage { Attachment = new byte[9_000_000] }.Write());
        message.Subject.Should().Be("Your subscription renews soon");
    }

    [Fact]
    public void OldTextIsReadInItsOwnCodePage()
    {
        string name = "Caf" + (char)0xE9;
        MsgFile.Read(new MadeUpMessage { Unicode = false, SenderName = name }.Write()).SenderName.Should().Be(name);
        MsgFile.Read(new MadeUpMessage { Unicode = false, CodePage = 65001, SenderName = name }.Write()).SenderName.Should().Be(name);
    }

    [Fact]
    public void HtmlBecomesPlainText()
    {
        const string html = "<html><head><title>x</title></head><style>p { color: red }</style><body><p>Total:&nbsp;<b>$9.99</b></p>"
            + "<script>steal()</script><!-- hidden --><a href=\"https://evil.example.com\">Cancel</a><img src=\"https://evil.example.com/p\"></body></html>";
        MsgFile.Read(new MadeUpMessage { Body = null, Html = Encoding.UTF8.GetBytes(html), CodePage = 65001 }.Write()).Text
            .Should().Be("Total: $9.99 \nCancel");
    }

    [Fact]
    public void WithoutHeadersTheStoredAddressesAreUsed()
    {
        MailMessage message = MsgFile.Read(new MadeUpMessage { Headers = null, StoredRecipient = "Someone@Example.com" }.Write());
        message.SenderAddress.Should().Be(MadeUpMessage.Sender);
        message.Recipients.Should().Equal(MadeUpMessage.Recipient);
        (message.HasHeaders, message.IsBulk, message.SenderCheck).Should().Be((false, false, SenderCheck.Unknown));
    }

    [Fact]
    public void ANameThatLooksLikeAnotherAddressDoesNotMislead()
    {
        string headers = "From: \"billing@bank.example.com\" <thief@evil.example.com>\r\n";
        MsgFile.Read(new MadeUpMessage { Headers = headers }.Write()).SenderAddress.Should().Be("thief@evil.example.com");
    }

    [Fact]
    public void OnlyTheNewestSenderCheckCounts()
    {
        // The second one could have been written by the sender.
        string headers = "Authentication-Results: mx.example.com; dmarc=fail\r\nAuthentication-Results: mx.example.com; dmarc=pass\r\n";
        MsgFile.Read(new MadeUpMessage { Headers = headers }.Write()).SenderCheck.Should().Be(SenderCheck.Failed);
    }

    [Fact]
    public void CharactersThatSteerATerminalOrHideAreDropped()
    {
        string subject = "Pay" + (char)0x1B + "[2J" + (char)0x202E + "pal" + (char)0x200B + (char)0x07 + "\r\nnow";
        MsgFile.Read(new MadeUpMessage { Subject = subject }.Write()).Subject.Should().Be("Pay [2Jpal now");
    }

    [Fact]
    public void DateFallsBackToTheHeaders()
    {
        string headers = "Date: Tue, 1 Dec 2026 10:30:00 -0500\r\n";
        MsgFile.Read(new MadeUpMessage { Delivered = null, Headers = headers }.Write()).Date.Should().Be(new DateTimeOffset(MadeUpMessage.Sent));
        MsgFile.Read(new MadeUpMessage { Delivered = null, Headers = "Date: soon\r\n" }.Write()).Date.Should().BeNull();
    }

    [Fact]
    public void WhatIsNoMessageIsRefused()
    {
        byte[][] files = [[], new byte[100], new byte[5_000], Encoding.ASCII.GetBytes(new string('x', 5_000))];
        foreach (byte[] file in files)
            FluentActions.Invoking(() => MsgFile.Read(file)).Should().Throw<MailFileException>();
    }

    [Fact]
    public void AListThatRunsInACircleIsRefused()
    {
        byte[] file = new MadeUpMessage().Write();
        int root = file.AsSpan().IndexOf(Encoding.Unicode.GetBytes("Root Entry"));
        // The root now holds itself, and is its own neighbor to the left.
        file.AsSpan(root + 76, 4).Clear();
        file.AsSpan(root + 68, 4).Clear();
        FluentActions.Invoking(() => MsgFile.Read(file)).Should().Throw<MailFileException>().WithMessage("*damaged*");
    }

    [Fact]
    public void DamagedFilesNeverCauseAnythingButARefusal()
    {
        byte[] good = new MadeUpMessage { Html = new byte[6_000], StoredRecipient = MadeUpMessage.Recipient }.Write();
        var random = new Random(20261229);
        long started = Stopwatch.GetTimestamp();
        int refused = 0;
        for (int i = 0; i < 4_000; i++)
        {
            byte[] bad = i % 4 == 0 ? good[..random.Next(good.Length)] : [.. good];
            for (int change = 0; change < 1 + i % 8 && bad.Length > 0; change++)
            {
                // Half of the changes hit the header, where they do the most.
                int at = random.Next(change % 2 == 0 ? Math.Min(512, bad.Length) : bad.Length);
                bad[at] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
            }
            try
            {
                MsgFile.Read(bad);
            }
            catch (MailFileException)
            {
                refused++;
            }
        }
        refused.Should().BeGreaterThan(500, "otherwise this damages nothing");
        Stopwatch.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void HtmlMadeToBeSlowIsNot()
    {
        long started = Stopwatch.GetTimestamp();
        foreach (string part in new[] { "<", "<script>", "<!--", "<style <", "&" })
            PlainText.FromHtml(string.Concat(Enumerable.Repeat(part, 1_000_000 / part.Length)));
        Stopwatch.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(40));
    }
}

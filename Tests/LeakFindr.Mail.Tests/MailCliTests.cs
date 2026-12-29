using LeakFindr.Mail.Cli;

namespace LeakFindr.Mail.Tests;

/// <summary>A real folder with made-up messages, read by the command as Matt runs it.</summary>
public sealed class MailCliTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 29);

    private readonly string _folder = Directory.CreateTempSubdirectory("LeakFindr.Mail.Tests").FullName;

    [Fact]
    public void TheCountsShowNothingFromTheMail()
    {
        Save("one", new MadeUpMessage().Write());
        Save("two", new MadeUpMessage { Headers = null, Subject = null }.Write());
        Save("bad", new byte[3_000]);
        File.WriteAllText(Path.Combine(_folder, "other.txt"), "not mail");
        (int exit, string output) = Run(_folder);
        exit.Should().Be(0);
        output.Should().Contain("Messages read: 2. Files that could not be read: 1.")
            .And.MatchRegex(@"sender: +2").And.MatchRegex(@"subject: +1").And.MatchRegex(@"way to unsubscribe: +1");
        foreach (string mail in new[] { "example.com", "Example Streaming", "renews", "15.49" })
            output.Should().NotContain(mail);
    }

    [Fact]
    public void TheMailIsListedOnlyWhenAskedFor()
    {
        Save("one", new MadeUpMessage().Write());
        Run(_folder, "--mail").Output.Should().Contain("do not share this part")
            .And.Contain("Your subscription renews soon").And.Contain(MadeUpMessage.Sender).And.Contain(MadeUpMessage.Recipient);
    }

    [Fact]
    public void TheListsAreShownAndTheOldAddressIsAskedFor()
    {
        Save("one", new MadeUpMessage().Write());
        (int exit, string output) = Run(["not an address", " " + MadeUpMessage.Recipient + " "], _folder, "--show");
        exit.Should().Be(0);
        output.Should().Contain("That is not a mail address").And.Contain("do not share this part")
            .And.Contain("SUBSCRIPTIONS: 1").And.Contain("$15.49, next 2027-01-01, last mail 2026-12-01")
            .And.Contain("[ ] Example Streaming <example.com>")
            .And.Contain("Accounts to move: 1. Moved already: 0.");
        string counts = output[output.IndexOf("END OF YOUR MAIL", StringComparison.Ordinal)..];
        counts.Should().NotContain("example.com").And.NotContain("Streaming");

        Run([""], _folder, "--show").Output.Should().Contain("SUBSCRIPTIONS: 1").And.NotContain("ACCOUNTS TO MOVE");
    }

    [Fact]
    public void NothingInTheFolderIsChanged()
    {
        byte[] message = new MadeUpMessage().Write();
        string path = Save("one", message);
        DateTime before = File.GetLastWriteTimeUtc(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Run(_folder).Exit.Should().Be(0);
        File.SetAttributes(path, FileAttributes.Normal);
        Directory.GetFiles(_folder).Should().Equal(path);
        File.ReadAllBytes(path).Should().Equal(message);
        File.GetLastWriteTimeUtc(path).Should().Be(before);
    }

    [Theory]
    [InlineData("CLAUDECODE")]
    [InlineData("CLAUDE_CODE_ENTRYPOINT")]
    public void MailIsNotReadInAClaudeSession(string variable)
    {
        Save("one", new MadeUpMessage().Write());
        var output = new StringWriter();
        int exit = MailCli.Run([_folder], output, f => MailFolder.Read(f, name => name == variable ? "1" : null, CancellationToken.None), () => null, Today);
        exit.Should().Be(1);
        output.ToString().Should().StartWith("error: Mail is not read in a Claude Code session.");
    }

    [Fact]
    public void AWrongCallIsExplained()
    {
        Run().Output.Should().StartWith("Usage:");
        Run("--shwo").Output.Should().StartWith("Usage:");
        Run(_folder, "--shwo").Output.Should().StartWith("Usage:");
        Run(Path.Combine(_folder, "missing")).Output.Should().StartWith("error: There is no folder with that name.");
    }

    [Fact]
    public void AnUnexpectedErrorIsNotQuoted()
    {
        var output = new StringWriter();
        MailCli.Run([_folder], output, _ => throw new InvalidOperationException("from " + MadeUpMessage.Sender), () => null, Today).Should().Be(1);
        output.ToString().Trim().Should().Be("error: InvalidOperationException");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Save(string name, byte[] content)
    {
        string path = Path.Combine(_folder, name + ".msg");
        File.WriteAllBytes(path, content);
        return path;
    }

    private static (int Exit, string Output) Run(params string[] args) => Run([], args);

    private static (int Exit, string Output) Run(string[] answers, params string[] args)
    {
        var output = new StringWriter();
        var typed = new Queue<string>(answers);
        // The tests may themselves run in a Claude session, where only made-up mail like this is read.
        int exit = MailCli.Run(args, output, folder => MailFolder.Read(folder, _ => null, CancellationToken.None), () => typed.TryDequeue(out string? line) ? line : null, Today);
        return (exit, output.ToString());
    }
}

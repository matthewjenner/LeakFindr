using LeakFindr.Tests;
using Spectre.Console;

namespace LeakFindr.Cli.Tests;

public sealed class CliTests
{
    [Fact]
    public void VersionPrintsTheVersion()
    {
        (int exit, string output) = Run("version");
        exit.Should().Be(0);
        output.Trim().Should().MatchRegex(@"^LeakFindr \d+\.\d+\.\d+$");
    }

    [Fact]
    public void MistypedSecretsAreNotEchoed()
    {
        string[][] attempts =
        [
            [Canary.Token],
            ["version", "--" + Canary.Token],
            ["version", "--token", Canary.Token],
            ["version", "--token=" + Canary.Token],
            ["version", Canary.Card],
            [Canary.Account],
        ];
        foreach (string[] attempt in attempts)
            Canary.AssertAbsent(Run(attempt).Output);
    }

    [Fact]
    public void AnUnknownOptionIsAnErrorNotIgnored()
    {
        (int exit, string output) = Run("version", "--lvie");
        exit.Should().NotBe(0);
        output.Should().Contain("error:").And.Contain("lvie");
    }

    [Fact]
    public void AnUnknownCommandFails()
    {
        (int exit, string output) = Run("nonsense");
        exit.Should().NotBe(0);
        output.Should().Contain("error:");
    }

    private static (int Exit, string Output) Run(params string[] args)
    {
        var writer = new StringWriter();
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
        });
        // Wide, so that wrapping cannot break a canary in two and hide it.
        console.Profile.Width = 2000;
        return (CliApp.Run(args, console), writer.ToString());
    }
}

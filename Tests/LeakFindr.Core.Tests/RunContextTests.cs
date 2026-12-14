namespace LeakFindr.Core.Tests;

/// <summary>Claude never runs LeakFindr against real accounts.</summary>
public sealed class RunContextTests
{
    [Fact]
    public void SandboxIsTheDefaultEverywhere()
    {
        RunContext.Resolve(live: false, _ => null).Scope.Should().Be("sandbox");
        RunContext.Resolve(live: false, _ => "1").Scope.Should().Be("sandbox");
    }

    [Theory]
    [InlineData("CLAUDECODE")]
    [InlineData("CLAUDE_CODE_ENTRYPOINT")]
    public void LiveIsRefusedInAClaudeSession(string variable)
    {
        Action act = () => RunContext.Resolve(live: true, name => name == variable ? "1" : null);
        act.Should().Throw<LiveModeBlockedException>();
    }

    [Fact]
    public void LiveWorksInAnOrdinaryTerminal() =>
        RunContext.Resolve(live: true, _ => null).Scope.Should().Be("live");
}

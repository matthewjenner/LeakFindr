using LeakFindr.Core;
using LeakFindr.Core.Providers;
using LeakFindr.Tests;
using Spectre.Console;

namespace LeakFindr.Cli.Tests;

/// <summary>The real command tree on fake services.</summary>
public sealed class CliTests
{
    private readonly FakeWorld _world = new();

    [Fact]
    public async Task VersionPrintsTheVersion()
    {
        (int exit, string output) = await RunAsync("version");
        exit.Should().Be(0);
        output.Trim().Should().MatchRegex(@"^LeakFindr \d+\.\d+\.\d+$");
    }

    [Fact]
    public async Task MistypedSecretsAreNotEchoed()
    {
        string[][] attempts =
        [
            [Canary.Token],
            ["version", "--" + Canary.Token],
            ["version", "--token", Canary.Token],
            ["version", "--token=" + Canary.Token],
            ["setup", Canary.ApiSecret],
            ["setup", "--secret", Canary.ApiSecret],
            ["version", Canary.Card],
            [Canary.Account],
        ];
        foreach (string[] attempt in attempts)
        {
            (int exit, string output) = await RunAsync(attempt);
            exit.Should().NotBe(0);
            Canary.AssertAbsent(output);
        }
    }

    [Fact]
    public async Task AnUnknownOptionIsAnErrorNotIgnored()
    {
        (int exit, string output) = await RunAsync("sync", "--lvie");
        exit.Should().NotBe(0);
        output.Should().Contain("error:").And.Contain("lvie");
    }

    [Fact]
    public async Task AnUnknownCommandFails()
    {
        (int exit, string output) = await RunAsync("nonsense");
        exit.Should().NotBe(0);
        output.Should().Contain("error:");
    }

    [Fact]
    public async Task SandboxIsTheDefaultAndLiveMustBeAskedFor()
    {
        var asked = new List<bool>();
        await CliApp.RunAsync(["accounts"], TestConsole().Console, live => Open(live));
        await CliApp.RunAsync(["accounts", "--live"], TestConsole().Console, live => Open(live));
        asked.Should().Equal(false, true);

        Core.Services.AppServices Open(bool live)
        {
            asked.Add(live);
            return _world.Services;
        }
    }

    [Fact]
    public async Task ConnectAccountsAndSyncWorkAndShowNoCanary()
    {
        _world.Provider.Changes = _ => FakeProvider.Page([FakeProvider.Purchase("t1")]);
        (int connect, string connected) = await RunAsync("connect");
        (int accounts, string listed) = await RunAsync("accounts");
        (int sync, string synced) = await RunAsync("sync");
        (int connections, string shown) = await RunAsync("connections");
        (connect, accounts, sync, connections).Should().Be((0, 0, 0, 0));
        listed.Should().Contain("Everyday Card").And.Contain("...1234");
        synced.Should().Contain("Up to date");
        Canary.AssertAbsent(connected + listed + synced + shown);
    }

    [Fact]
    public async Task ErrorsAreExplainedWithoutCanaries()
    {
        await RunAsync("connect");
        foreach (string leak in Canary.Leaks)
        {
            _world.Provider.Changes = _ => throw new ProviderException(ProviderProblem.Refused, leak);
            (int exit, string output) = await RunAsync("sync");
            exit.Should().Be(1);
            Canary.AssertAbsent(output);
        }
    }

    [Fact]
    public async Task ConnectingTheSameBankTwiceIsRefused()
    {
        await RunAsync("connect");
        (int exit, string output) = await RunAsync("connect");
        exit.Should().Be(1);
        output.Should().Contain("already connected");
        _world.Provider.Exchanges.Should().Be(1);
    }

    [Fact]
    public async Task LiveShowsTheBudgetAndCannotConnectWithoutAQuestionAnswered()
    {
        var world = new FakeWorld(live: true) { Counter = { Used = 3 } };
        (_, string shown) = await RunAsync(world, "connections");
        shown.Should().Contain("3 of 10 used, 7 left");
        // This console cannot answer questions, so the confirmation fails, and that must cost nothing.
        (int exit, _) = await RunAsync(world, "connect");
        exit.Should().Be(1);
        world.Provider.Exchanges.Should().Be(0);
        world.Counter.Used.Should().Be(3);
    }

    [Fact]
    public async Task TheCountCanBeCorrected()
    {
        var world = new FakeWorld(live: true);
        (_, string output) = await RunAsync(world, "connections", "--used", "4");
        output.Should().Contain("4 of 10 used");
    }

    [Fact]
    public async Task TheReportShowsRecurringChargesAndNoCanary()
    {
        _world.Provider.Changes = _ => FakeProvider.Page(
        [
            .. Enumerable.Range(0, 5).Select(i => FakeProvider.Purchase("s" + i, 15.49m) with { Date = new DateOnly(2026, 12, 5).AddMonths(-i) }),
            .. Canary.Leaks.Select((leak, i) => FakeProvider.Purchase("l" + i, 50m + i) with { Merchant = leak, Description = leak }),
        ]);
        await RunAsync("connect");
        await RunAsync("sync");
        (int exit, string output) = await RunAsync("report");
        exit.Should().Be(0);
        output.Should().Contain("Synthetic Streaming").And.Contain("Monthly").And.Contain("$185.88");
        Canary.AssertAbsent(output);
    }

    [Fact]
    public async Task AStatementCanBeImported()
    {
        _world.Files.Stored["statement"] = "Date,Description,Type,Amount\n12/01/2026,SHOP,Purchase,5.00\n";
        (int exit, string output) = await RunAsync("import", "statement");
        exit.Should().Be(0);
        output.Should().Contain("Apple Card: 1 transactions added");
    }

    [Fact]
    public async Task NothingIsExportedOrRemovedWithoutAnAnswer()
    {
        // This console cannot answer questions.
        await RunAsync("connect");
        foreach (string[] command in new string[][] { ["export", "out.csv"], ["disconnect"], ["wipe"] })
            (await RunAsync(command)).Exit.Should().Be(1);
        _world.Files.Stored.Should().BeEmpty();
        _world.Provider.Removed.Should().Be(0);
        _world.Data.Stored.Connections.Should().ContainSingle();
    }

    [Fact]
    public async Task ABlockedLiveModeIsExplained()
    {
        (IAnsiConsole console, StringWriter writer) = TestConsole();
        int exit = await CliApp.RunAsync(["sync", "--live"], console, _ => throw new LiveModeBlockedException());
        exit.Should().Be(1);
        writer.ToString().Should().Contain("error: Live mode does not run in a Claude Code session.");
    }

    private Task<(int Exit, string Output)> RunAsync(params string[] args) => RunAsync(_world, args);

    private static async Task<(int Exit, string Output)> RunAsync(FakeWorld world, params string[] args)
    {
        (IAnsiConsole console, StringWriter writer) = TestConsole();
        return (await CliApp.RunAsync(args, console, _ => world.Services), writer.ToString());
    }

    private static (IAnsiConsole Console, StringWriter Writer) TestConsole()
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
        return (console, writer);
    }
}

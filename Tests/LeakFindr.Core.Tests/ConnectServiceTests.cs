using LeakFindr.Core.Providers;
using LeakFindr.Core.Services;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

/// <summary>Plaid's trial allows ten connections, ever. None may be wasted.</summary>
public sealed class ConnectServiceTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LinkingAloneUsesNothing()
    {
        var world = new FakeWorld(live: true);
        using PendingConnection? pending = await world.Services.Connect.LinkAsync(Stop);
        pending!.Accounts.Should().HaveCount(2);
        world.Provider.Exchanges.Should().Be(0);
        world.Services.Budget.Used.Should().Be(0);
    }

    [Fact]
    public async Task KeepingUsesExactlyOne()
    {
        var world = new FakeWorld(live: true);
        await world.ConnectAsync();
        world.Provider.Exchanges.Should().Be(1);
        world.Services.Budget.Used.Should().Be(1);
        world.Services.Budget.Remaining.Should().Be(9);
        world.Data.Stored.Connections.Should().ContainSingle();
        world.Data.Stored.Accounts.Should().HaveCount(2);
        world.Secrets.Stored.Should().ContainKey("plaid/item/item1");
    }

    [Fact]
    public async Task ASecondLinkToTheSameInstitutionIsRefusedBeforeItCosts()
    {
        var world = new FakeWorld(live: true);
        await world.ConnectAsync("ins_1");
        Func<Task> again = () => world.ConnectAsync("ins_1");
        (await again.Should().ThrowAsync<LeakFindrException>()).WithMessage("*already connected*");
        world.Provider.Exchanges.Should().Be(1);
        world.Services.Budget.Used.Should().Be(1);
    }

    [Fact]
    public async Task ASecondLoginIsPossibleOnPurpose()
    {
        var world = new FakeWorld(live: true);
        await world.ConnectAsync("ins_1");
        await world.ConnectAsync("ins_1", secondLogin: true);
        world.Services.Budget.Used.Should().Be(2);
    }

    [Fact]
    public async Task TheEleventhIsRefusedBeforeTheBrowserOpens()
    {
        var world = new FakeWorld(live: true) { Counter = { Used = 10 } };
        Func<Task> act = () => world.Services.Connect.LinkAsync(Stop);
        (await act.Should().ThrowAsync<LeakFindrException>()).WithMessage("*10 trial connections are used*");
        world.Browser.Opened.Should().BeEmpty();
    }

    [Fact]
    public async Task ClosingThePageUsesNothing()
    {
        var world = new FakeWorld(live: true);
        world.Provider.Progress.Enqueue(new LinkProgress(LinkState.Waiting));
        world.Provider.Progress.Enqueue(new LinkProgress(LinkState.Abandoned));
        (await world.Services.Connect.LinkAsync(Stop)).Should().BeNull();
        world.Services.Budget.Used.Should().Be(0);
    }

    [Fact]
    public async Task AHiccupWhileWaitingDoesNotLoseTheLink()
    {
        var world = new FakeWorld();
        world.Provider.CheckFailsOnceWith = ProviderProblem.NoAnswer;
        using PendingConnection? pending = await world.Services.Connect.LinkAsync(Stop);
        pending.Should().NotBeNull();
    }

    [Fact]
    public async Task WaitingEndsWhenThePageExpires()
    {
        var world = new FakeWorld();
        for (int i = 0; i < 1000; i++)
            world.Provider.Progress.Enqueue(new LinkProgress(LinkState.Waiting));
        Func<Task> act = () => world.Services.Connect.LinkAsync(Stop);
        (await act.Should().ThrowAsync<LeakFindrException>()).WithMessage("*expired*");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task IfTheResultCouldNotBeStoredNothingIsUsed(bool secretsBroken, bool dataBroken)
    {
        var world = new FakeWorld(live: true);
        using PendingConnection? pending = await world.Services.Connect.LinkAsync(Stop);
        world.Secrets.Broken = secretsBroken;
        world.Data.Broken = dataBroken;
        Func<Task> act = () => world.Services.Connect.KeepAsync(pending!, secondLogin: false, Stop);
        await act.Should().ThrowAsync<LeakFindrException>();
        world.Provider.Exchanges.Should().Be(0);
        world.Counter.Used.Should().Be(0);
    }

    [Fact]
    public async Task ARefusedExchangeIsNotCounted()
    {
        var world = new FakeWorld(live: true);
        world.Provider.ExchangeFailsWith = ProviderProblem.Refused;
        await FluentActions.Awaiting(() => world.ConnectAsync()).Should().ThrowAsync<ProviderException>();
        world.Services.Budget.Used.Should().Be(0);
    }

    [Fact]
    public async Task AnUnansweredExchangeIsCountedBecauseItMayHaveHappened()
    {
        var world = new FakeWorld(live: true);
        world.Provider.ExchangeFailsWith = ProviderProblem.NoAnswer;
        (await FluentActions.Awaiting(() => world.ConnectAsync()).Should().ThrowAsync<LeakFindrException>()).WithMessage("*dashboard*");
        world.Services.Budget.Used.Should().Be(1);
    }

    [Fact]
    public async Task ReconnectingNeverUsesOne()
    {
        var world = new FakeWorld(live: true);
        await world.ConnectAsync();
        world.Counter.Used = 10;
        (await world.Services.Connect.ReconnectAsync("item1", Stop)).Should().BeTrue();
        world.Provider.Reconnects.Should().Be(1);
        world.Provider.Exchanges.Should().Be(1);
        world.Counter.Used.Should().Be(10);
    }

    [Fact]
    public async Task TheSandboxIsNotCounted()
    {
        var world = new FakeWorld();
        await world.ConnectAsync();
        world.Counter.Used.Should().Be(0);
        world.Services.Budget.Applies.Should().BeFalse();
    }

    [Fact]
    public async Task ALostCounterFallsBackToTheConnectionsOnFile()
    {
        var world = new FakeWorld(live: true);
        await world.ConnectAsync();
        world.Counter.Used = 0;
        world.Services.Budget.Used.Should().Be(1);
    }

    [Fact]
    public async Task TheCountCanBeCorrectedButNotBelowWhatIsOnFile()
    {
        var world = new FakeWorld(live: true);
        await world.ConnectAsync();
        world.Services.Budget.Correct(4);
        world.Services.Budget.Remaining.Should().Be(6);
        foreach (int wrong in new[] { 0, 11 })
            FluentActions.Invoking(() => world.Services.Budget.Correct(wrong)).Should().Throw<LeakFindrException>();
    }

    [Fact]
    public async Task WhatIsShownHoldsNoCanary()
    {
        var world = new FakeWorld();
        using PendingConnection? pending = await world.Services.Connect.LinkAsync(Stop);
        Canary.AssertAbsent(pending!.Institution + string.Join("\n", pending.Accounts));
        await world.Services.Connect.KeepAsync(pending, false, Stop);
        Canary.AssertAbsent(string.Join("\n", world.Services.Accounts.List()) + string.Join("\n", world.Services.Accounts.Connections()));
        pending.Accounts.Select(a => a.LastFour).Should().Equal("...1234", "...77");
    }
}

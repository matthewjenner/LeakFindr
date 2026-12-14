using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Services;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

public sealed class SyncServiceTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PagesAreReadToTheEndAndTheCursorIsKept()
    {
        FakeWorld world = await ConnectedAsync();
        var asked = new List<string?>();
        world.Provider.Changes = cursor =>
        {
            asked.Add(cursor);
            return cursor is null
                ? FakeProvider.Page([FakeProvider.Purchase("t1")], next: "c1", more: true)
                : FakeProvider.Page([FakeProvider.Purchase("t2")], next: "c2");
        };
        SyncResult result = (await world.Services.Sync.SyncAsync(Stop)).Single();
        result.Should().Be(new SyncResult("Synthetic Bank", SyncState.Done, 2));
        world.Data.Stored.Transactions.Select(t => t.Id).Should().Equal("t1", "t2");
        await world.Services.Sync.SyncAsync(Stop);
        asked.Should().Equal(null, "c1", "c2");
    }

    [Fact]
    public async Task ReadingEverythingAgainReplacesWhatWasThere()
    {
        FakeWorld world = await ConnectedAsync();
        world.Provider.Changes = _ => FakeProvider.Page([FakeProvider.Purchase("old"), FakeProvider.Purchase("kept")]);
        await world.Services.Sync.SyncAsync(Stop);
        Transaction imported = FakeProvider.Purchase("imported") with { AccountId = "import/CARD" };
        world.Data.Stored = world.Data.Stored.WithChanges([imported], []);
        string? asked = "not asked";
        world.Provider.Changes = cursor =>
        {
            asked = cursor;
            return FakeProvider.Page([FakeProvider.Purchase("kept", 7m)]);
        };
        await world.Services.Sync.SyncAsync(everything: true, Stop);
        asked.Should().BeNull();
        world.Data.Stored.Transactions.Select(t => t.Id).Should().BeEquivalentTo("imported", "kept");
        world.Provider.Exchanges.Should().Be(1);
    }

    [Fact]
    public async Task APendingPurchaseIsReplacedWhenItPosts()
    {
        FakeWorld world = await ConnectedAsync();
        world.Provider.Changes = _ => FakeProvider.Page([FakeProvider.Purchase("pending", 10m, pending: true)]);
        await world.Services.Sync.SyncAsync(Stop);
        world.Provider.Changes = _ => FakeProvider.Page([FakeProvider.Purchase("posted", 12m)], removed: ["pending"]);
        await world.Services.Sync.SyncAsync(Stop);
        Transaction only = world.Data.Stored.Transactions.Should().ContainSingle().Which;
        only.Amount.Should().Be(12m);
        only.Pending.Should().BeFalse();
    }

    [Fact]
    public async Task TheSameChangesTwiceDoNotDuplicate()
    {
        FakeWorld world = await ConnectedAsync();
        world.Provider.Changes = _ => FakeProvider.Page([FakeProvider.Purchase("t1"), FakeProvider.Purchase("t1", 5m)]);
        await world.Services.Sync.SyncAsync(Stop);
        await world.Services.Sync.SyncAsync(Stop);
        world.Data.Stored.Transactions.Should().ContainSingle().Which.Amount.Should().Be(5m);
    }

    [Fact]
    public async Task AChangeWhileReadingStartsOverWithoutHalfTheData()
    {
        FakeWorld world = await ConnectedAsync();
        bool failed = false;
        world.Provider.Changes = cursor =>
        {
            if (cursor is null)
                return FakeProvider.Page([FakeProvider.Purchase(failed ? "fresh" : "stale")], next: "c1", more: true);
            if (!failed)
            {
                failed = true;
                throw new ProviderException(ProviderProblem.RestartSync, "synthetic");
            }
            return FakeProvider.Page(next: "c2");
        };
        (await world.Services.Sync.SyncAsync(Stop)).Single().State.Should().Be(SyncState.Done);
        world.Data.Stored.Transactions.Should().ContainSingle().Which.Id.Should().Be("fresh");
    }

    [Fact]
    public async Task OneFailureDoesNotStopTheOthersOrLoseData()
    {
        FakeWorld world = await ConnectedAsync();
        await world.ConnectAsync("ins_2");
        int call = 0;
        world.Provider.Changes = _ => ++call == 1
            ? throw new ProviderException(ProviderProblem.NeedsReconnect, "synthetic")
            : FakeProvider.Page([FakeProvider.Purchase("t1")]);
        (await world.Services.Sync.SyncAsync(Stop)).Select(r => r.State).Should().Equal(SyncState.NeedsReconnect, SyncState.Done);
        world.Services.Accounts.Connections().Count(c => c.NeedsReconnect).Should().Be(1);
        world.Data.Stored.Transactions.Should().ContainSingle();
    }

    [Fact]
    public async Task APaidConnectionThatWasNotRecordedIsRecovered()
    {
        // As after a crash between storing the token and saving the data.
        FakeWorld world = await ConnectedAsync(live: true);
        world.Data.Stored = AppData.Empty;
        (await world.Services.Sync.SyncAsync(Stop)).Should().ContainSingle();
        world.Data.Stored.Connections.Should().ContainSingle().Which.Id.Should().Be("item1");
        world.Provider.Exchanges.Should().Be(1);
    }

    [Fact]
    public async Task StillPreparingIsReported()
    {
        FakeWorld world = await ConnectedAsync();
        world.Provider.Changes = _ => FakeProvider.Page(next: null, ready: false);
        (await world.Services.Sync.SyncAsync(Stop)).Single().State.Should().Be(SyncState.StillPreparing);
    }

    [Fact]
    public async Task ResultsHoldNoCanary()
    {
        FakeWorld world = await ConnectedAsync();
        foreach (string leak in Canary.Leaks)
        {
            world.Provider.Changes = _ => throw new ProviderException(ProviderProblem.Refused, leak);
            Canary.AssertAbsent(string.Join("\n", await world.Services.Sync.SyncAsync(Stop)));
        }
    }

    private static async Task<FakeWorld> ConnectedAsync(bool live = false)
    {
        var world = new FakeWorld(live);
        await world.ConnectAsync();
        return world;
    }
}

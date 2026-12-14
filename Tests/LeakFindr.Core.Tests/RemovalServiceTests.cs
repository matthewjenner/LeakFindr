using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Services;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

/// <summary>Access ends at Plaid first, then the data goes, and the count of used connections stays.</summary>
public sealed class RemovalServiceTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DisconnectingEndsAccessAndDeletesOnlyThatConnection()
    {
        FakeWorld world = await WithTwoBanksAsync();
        Removed removed = await world.Services.Removal.DisconnectAsync("item1", Stop);
        removed.Should().Be(new Removed("Synthetic Bank", 1, 1, Revocation.Revoked));
        world.Provider.Removed.Should().Be(1);
        world.Data.Stored.Connections.Should().ContainSingle().Which.Id.Should().Be("item2");
        world.Data.Stored.Transactions.Should().ContainSingle().Which.AccountId.Should().Be("b");
        world.Secrets.Stored.Keys.Should().NotContain("plaid/item/item1").And.Contain("plaid/item/item2");
    }

    [Fact]
    public async Task TheCountOfUsedConnectionsSurvives()
    {
        FakeWorld world = await WithTwoBanksAsync();
        // As if the counter had been lost: the connections on file are then the only proof.
        world.Counter.Used = 0;
        await world.Services.Removal.DisconnectAsync("item1", Stop);
        world.Services.Budget.Used.Should().Be(2);
        await world.Services.Removal.WipeAsync(Stop);
        world.Services.Budget.Used.Should().Be(2);
    }

    [Theory]
    [InlineData(ProviderProblem.NoAnswer)]
    [InlineData(ProviderProblem.Refused)]
    public async Task IfPlaidCannotBeToldNothingIsDeleted(ProviderProblem problem)
    {
        FakeWorld world = await WithTwoBanksAsync();
        world.Provider.Removals.Enqueue(problem);
        AppData before = world.Data.Stored;
        await FluentActions.Awaiting(() => world.Services.Removal.DisconnectAsync("item1", Stop)).Should().ThrowAsync<ProviderException>();
        world.Data.Stored.Should().BeSameAs(before);
        world.Secrets.Stored.Should().ContainKey("plaid/item/item1");
    }

    [Fact]
    public async Task AConnectionPlaidNoLongerKnowsIsDeleted()
    {
        FakeWorld world = await WithTwoBanksAsync();
        world.Provider.Removals.Enqueue(ProviderProblem.AlreadyGone);
        (await world.Services.Removal.DisconnectAsync("item1", Stop)).Revocation.Should().Be(Revocation.Revoked);
        world.Data.Stored.Connections.Should().ContainSingle();
    }

    [Fact]
    public async Task AMissingTokenIsSaidNotHidden()
    {
        FakeWorld world = await WithTwoBanksAsync();
        world.Secrets.Stored.Remove("plaid/item/item1");
        (await world.Services.Removal.DisconnectAsync("item1", Stop)).Revocation.Should().Be(Revocation.TokenMissing);
    }

    [Fact]
    public async Task AWipeLeavesNothingButTheCount()
    {
        FakeWorld world = await WithTwoBanksAsync();
        Import(world);
        WipeResult result = await world.Services.Removal.WipeAsync(Stop);
        result.Complete.Should().BeTrue();
        result.Removed.Should().HaveCount(3);
        world.Provider.Removed.Should().Be(2);
        world.Data.Deleted.Should().BeTrue();
        world.Secrets.Stored.Should().BeEmpty();
    }

    [Fact]
    public async Task AWipeKeepsWhatItNeedsToTryAgain()
    {
        FakeWorld world = await WithTwoBanksAsync();
        world.Provider.Removals.Enqueue(ProviderProblem.NoAnswer);
        WipeResult first = await world.Services.Removal.WipeAsync(Stop);
        first.Complete.Should().BeFalse();
        first.NotRevoked.Should().ContainSingle();
        world.Secrets.Stored.Keys.Should().BeEquivalentTo("plaid/item/item1", "plaid/client-id", "plaid/secret");
        (await world.Services.Removal.WipeAsync(Stop)).Complete.Should().BeTrue();
        world.Secrets.Stored.Should().BeEmpty();
    }

    [Fact]
    public async Task AWipeWorksWhenTheDataIsDamaged()
    {
        FakeWorld world = await WithTwoBanksAsync();
        world.Data.Unreadable = true;
        (await world.Services.Removal.WipeAsync(Stop)).Complete.Should().BeTrue();
        world.Provider.Removed.Should().Be(2);
        world.Data.Deleted.Should().BeTrue();
        world.Secrets.Stored.Should().BeEmpty();
    }

    [Fact]
    public async Task AnImportedAccountIsRemovedWithoutAskingPlaid()
    {
        FakeWorld world = await WithTwoBanksAsync();
        Import(world);
        RemovableView imported = world.Services.Accounts.Removable().Single(r => r.Imported);
        (await world.Services.Removal.DisconnectAsync(imported.Id, Stop)).Should().Be(new Removed("Apple Card", 1, 1, Revocation.NotNeeded));
        world.Provider.Removed.Should().Be(0);
        world.Data.Stored.Connections.Should().HaveCount(2);
    }

    private static void Import(FakeWorld world)
    {
        world.Files.Stored["statement"] = "Date,Description,Type,Amount\n12/01/2026,SHOP,Purchase,5.00\n";
        world.Services.Import.Import("statement");
    }

    private static async Task<FakeWorld> WithTwoBanksAsync()
    {
        var world = new FakeWorld(live: true);
        world.Services.Setup.Save(Canary.ClientId.ToCharArray(), Canary.ApiSecret.ToCharArray());
        await world.ConnectAsync("ins_1");
        await world.ConnectAsync("ins_2");
        world.Data.Stored = world.Data.Stored with
        {
            Accounts = [new Account("a", "item1", "Card", "credit card", "1234"), new Account("b", "item2", "Card", "credit card", "1234")],
            Transactions = [FakeProvider.Purchase("t1") with { AccountId = "a" }, FakeProvider.Purchase("t2") with { AccountId = "b" }],
        };
        return world;
    }
}

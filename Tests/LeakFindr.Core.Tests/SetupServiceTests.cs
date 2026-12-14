using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

public sealed class SetupServiceTests
{
    [Fact]
    public void KeysAreTrimmedStoredAndCleared()
    {
        var world = new FakeWorld();
        char[] id = (" " + Canary.ClientId + "\r\n").ToCharArray();
        char[] secret = (Canary.ApiSecret + " ").ToCharArray();
        world.Services.Setup.Save(id, secret);
        world.Secrets.Stored["plaid/client-id"].Should().Be(Canary.ClientId);
        world.Secrets.Stored["plaid/secret"].Should().Be(Canary.ApiSecret);
        id.Concat(secret).Should().OnlyContain(c => c == '\0');
    }

    [Fact]
    public void ABadPasteStoresNothingAndIsNotQuoted()
    {
        var world = new FakeWorld();
        char[] id = Canary.ClientId.ToCharArray();
        char[] secret = (Canary.ApiSecret + " " + Canary.ApiSecret).ToCharArray();
        Action act = () => world.Services.Setup.Save(id, secret);
        Canary.AssertAbsent(act.Should().Throw<LeakFindrException>().Which.ToString());
        world.Secrets.Stored.Should().BeEmpty();
        id.Concat(secret).Should().OnlyContain(c => c == '\0');
    }

    [Fact]
    public async Task VerifyingUsesNoConnection()
    {
        var world = new FakeWorld(live: true);
        await world.Services.Setup.VerifyAsync(TestContext.Current.CancellationToken);
        world.Provider.Exchanges.Should().Be(0);
        world.Counter.Used.Should().Be(0);
    }
}

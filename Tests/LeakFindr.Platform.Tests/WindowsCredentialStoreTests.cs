using System.Text;
using LeakFindr.Core;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Secrets;
using LeakFindr.Platform.Secrets;
using LeakFindr.Tests;

namespace LeakFindr.Platform.Tests;

/// <summary>Against the real Windows Credential Manager, with synthetic values under a prefix of this test's own.</summary>
public sealed class WindowsCredentialStoreTests : IDisposable
{
    private static readonly SecretName Name = new("teller/enrollment-1");
    private readonly WindowsCredentialStore _store = new("LeakFindr.Test." + Guid.NewGuid().ToString("N") + "/");

    public void Dispose()
    {
        foreach (SecretName name in _store.List())
            _store.Delete(name);
    }

    [Fact]
    public void ASecretIsStoredReplacedListedAndDeleted()
    {
        _store.Read(Name).Should().BeNull();
        _store.List().Should().BeEmpty();

        Save("first");
        Save("second");
        using (SecretBytes? read = _store.Read(Name))
            Encoding.UTF8.GetString(read!.Span).Should().Be("second");
        _store.List().Should().Equal(Name);

        _store.Delete(Name).Should().BeTrue();
        _store.Delete(Name).Should().BeFalse();
        _store.Read(Name).Should().BeNull();
    }

    [Fact]
    public void ListingDoesNotDamageTheStoredValue()
    {
        Save("synthetic");
        _store.List();
        using SecretBytes? read = _store.Read(Name);
        Encoding.UTF8.GetString(read!.Span).Should().Be("synthetic");
    }

    [Fact]
    public void TheLargestSecretFitsAndALargerOneIsRefused()
    {
        using (SecretBytes largest = SecretBytes.Random(WindowsCredentialStore.MaxSecretLength))
        {
            _store.Write(Name, largest);
            using SecretBytes? read = _store.Read(Name);
            read!.Span.SequenceEqual(largest.Span).Should().BeTrue();
        }
        using SecretBytes tooLarge = SecretBytes.Random(WindowsCredentialStore.MaxSecretLength + 1);
        ((Action)(() => _store.Write(Name, tooLarge))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ErrorsAndNamesHoldNoCanary()
    {
        Save(Canary.Token);
        Canary.AssertAbsent(string.Join("\n", _store.List()));
        using SecretBytes tooLarge = SecretBytes.TakeFrom(string.Concat(Enumerable.Repeat(Canary.Token, 200)).ToCharArray());
        Exception error = ((Action)(() => _store.Write(Name, tooLarge))).Should().Throw<ArgumentException>().Which;
        Canary.AssertAbsent(error + SafeError.Describe(error));
    }

    // Only means something in Claude's own runs; RunContextTests cover the rule itself everywhere.
    [Fact]
    public void LiveIsRefusedWhenClaudeRunsThis()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDECODE")), "Not a Claude Code session.");
        ((Action)(() => RunContexts.Resolve(live: true))).Should().Throw<LiveModeBlockedException>();
    }

    private void Save(string value) => new SecretEntry(_store).Save(Name, value.ToCharArray());
}

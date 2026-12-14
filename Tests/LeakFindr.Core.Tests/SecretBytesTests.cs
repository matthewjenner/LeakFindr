using System.Text;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Tests;

public sealed class SecretBytesTests
{
    [Fact]
    public void DisposeZeroesTheBufferAndEndsAccess()
    {
        SecretBytes secret = SecretBytes.CopyFrom("synthetic"u8);
        // The same memory, seen from outside, as a debugger or a dump would.
        ReadOnlySpan<byte> memory = secret.Span;
        Encoding.UTF8.GetString(memory).Should().Be("synthetic");
        secret.Dispose();
        memory.ToArray().Should().OnlyContain(b => b == 0);
        IsDisposed(secret).Should().BeTrue();
    }

    [Fact]
    public void AnExceptionDuringUseStillZeroes()
    {
        SecretBytes secret = SecretBytes.CopyFrom("synthetic"u8);
        ReadOnlySpan<byte> memory = secret.Span;
        try
        {
            using (secret)
                throw new InvalidOperationException();
        }
        catch (InvalidOperationException)
        {
        }
        memory.ToArray().Should().OnlyContain(b => b == 0);
    }

    [Fact]
    public void TakingTypedCharactersZeroesThem()
    {
        char[] typed = "p\u00e4ss".ToCharArray();
        using SecretBytes secret = SecretBytes.TakeFrom(typed);
        Encoding.UTF8.GetString(secret.Span).Should().Be("p\u00e4ss");
        typed.Should().OnlyContain(c => c == '\0');
    }

    [Fact]
    public void RandomKeysDiffer()
    {
        using SecretBytes a = SecretBytes.Random(32);
        using SecretBytes b = SecretBytes.Random(32);
        a.Span.SequenceEqual(b.Span).Should().BeFalse();
    }

    [Fact]
    public void EnteringASecretStoresItAndClearsEverything()
    {
        var store = new MemoryStore();
        char[] typed = "synthetic".ToCharArray();
        new SecretEntry(store).Save(new SecretName("teller/app"), typed);
        store.Stored["teller/app"].Should().Be("synthetic");
        typed.Should().OnlyContain(c => c == '\0');
        IsDisposed(store.Last!).Should().BeTrue();
    }

    [Fact]
    public void AFailedSaveClearsEverythingToo()
    {
        var store = new MemoryStore { Fails = true };
        char[] typed = "synthetic".ToCharArray();
        Action act = () => new SecretEntry(store).Save(new SecretName("teller/app"), typed);
        act.Should().Throw<InvalidOperationException>();
        typed.Should().OnlyContain(c => c == '\0');
        IsDisposed(store.Last!).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("star*")]
    [InlineData("back\\slash")]
    public void NamesAreRestricted(string name)
    {
        Action act = () => _ = new SecretName(name);
        act.Should().Throw<ArgumentException>();
    }

    private static bool IsDisposed(SecretBytes secret)
    {
        try
        {
            _ = secret.Span.Length;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    private sealed class MemoryStore : ISecretStore
    {
        public Dictionary<string, string> Stored { get; } = [];

        public SecretBytes? Last { get; private set; }

        public bool Fails { get; init; }

        public void Write(SecretName name, SecretBytes secret)
        {
            Last = secret;
            if (Fails)
                throw new InvalidOperationException("The store is unavailable.");
            Stored[name.Value] = Encoding.UTF8.GetString(secret.Span);
        }

        public SecretBytes? Read(SecretName name) => null;

        public bool Delete(SecretName name) => Stored.Remove(name.Value);

        public IReadOnlyList<SecretName> List() => [.. Stored.Keys.Select(k => new SecretName(k))];
    }
}

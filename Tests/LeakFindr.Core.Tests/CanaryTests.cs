using LeakFindr.Core.Diagnostics;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Secrets;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

/// <summary>No canary gets out through a log line, an error or a secret's own wrapper. Grows with every operation.</summary>
public sealed class CanaryTests
{
    private sealed class MemorySink : ILogSink
    {
        public List<string> Lines { get; } = [];

        public void Write(LogLevel level, string line) => Lines.Add(line);
    }

    public static TheoryData<int> Leaks => [.. Enumerable.Range(0, Canary.Leaks.Length)];

    [Fact]
    public void EveryCanaryIsInSomeLeak()
    {
        string leaks = string.Join("\n", Canary.Leaks);
        Canary.All.Should().OnlyContain(canary => leaks.Contains(canary), "otherwise these tests prove nothing about it");
    }

    [Theory, MemberData(nameof(Leaks))]
    public void LogsHoldNoCanary(int leak)
    {
        var sink = new MemorySink();
        var log = new SafeLog(sink);
        string message = Canary.Leaks[leak];
        log.Info(message);
        log.Warning(message);
        log.Error(message, new HttpRequestException(message, new InvalidOperationException(message)));
        sink.Lines.Should().HaveCount(3);
        Canary.AssertAbsent(string.Join("\n", sink.Lines));
    }

    [Theory, MemberData(nameof(Leaks))]
    public void ErrorsHoldNoCanary(int leak) =>
        Canary.AssertAbsent(SafeError.Describe(new AggregateException(new HttpRequestException(Canary.Leaks[leak]))));

    [Fact]
    public void ErrorsLeaveOutTheDataDictionary()
    {
        var error = new InvalidOperationException("failed");
        error.Data["request"] = Canary.Token;
        SafeError.Describe(error).Should().Be("InvalidOperationException: failed");
    }

    [Fact]
    public void ASecretPrintsAsAMask()
    {
        using SecretBytes secret = SecretBytes.TakeFrom(Canary.Token.ToCharArray());
        $"{secret}".Should().Be(SecretBytes.Mask);
    }

    [Fact]
    public void ASecretPassedAsANameIsNotQuoted()
    {
        Action act = () => _ = new SecretName(Canary.Token + " ");
        Canary.AssertAbsent(act.Should().Throw<ArgumentException>().Which.ToString());
    }
}

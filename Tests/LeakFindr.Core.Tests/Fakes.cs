using System.Text;
using LeakFindr.Core;
using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Secrets;
using LeakFindr.Core.Services;

namespace LeakFindr.Tests;

/// <summary>The services on fakes: no network, no files, no credential store, synthetic data only.</summary>
internal sealed class FakeWorld
{
    public FakeWorld(bool live = false)
    {
        // "Live" here only turns on the rules for live; every part is a fake.
        Context = RunContext.Resolve(live, _ => null);
        Services = new AppServices(Context, Provider, Secrets, Data, Counter, Browser, Files, new InstantTime());
    }

    public RunContext Context { get; }
    public FakeProvider Provider { get; } = new();
    public MemorySecrets Secrets { get; } = new();
    public MemoryData Data { get; } = new();
    public MemoryCounter Counter { get; } = new();
    public FakeBrowser Browser { get; } = new();
    public MemoryFiles Files { get; } = new();
    public AppServices Services { get; }

    /// <summary>Links and keeps a login, as a person would.</summary>
    public async Task ConnectAsync(string institutionId = "ins_1", bool secondLogin = false)
    {
        Provider.InstitutionId = institutionId;
        using PendingConnection? pending = await Services.Connect.LinkAsync(CancellationToken.None);
        await Services.Connect.KeepAsync(pending!, secondLogin, CancellationToken.None);
    }
}

/// <summary>A provider that answers from a script. Its names hold account numbers, as real ones sometimes do.</summary>
internal sealed class FakeProvider : ITransactionProvider
{
    private int _items;

    public string InstitutionId { get; set; } = "ins_1";
    public int Exchanges { get; private set; }
    public int Reconnects { get; private set; }
    public Queue<LinkProgress?> Progress { get; } = new();
    public ProviderProblem? CheckFailsOnceWith { get; set; }
    public ProviderProblem? ExchangeFailsWith { get; set; }
    public Func<string?, ChangePage> Changes { get; set; } = _ => Page();

    public static ProviderAccount[] Accounts { get; } =
        [new("acc_1", "Everyday Card " + Canary.Card, "credit card", "1234"), new("acc_2", "Savings", "savings", "77")];

    public static ChangePage Page(
        Transaction[]? changed = null, string[]? removed = null, string? next = "cursor-1", bool more = false, bool ready = true) =>
        new(changed ?? [], removed ?? [], Accounts, next, more, ready);

    public static Transaction Purchase(string id, decimal amount = 9.99m, bool pending = false) =>
        new(id, "acc_1", new DateOnly(2026, 12, 1), amount, "USD", "Synthetic Streaming", "Synthetic Streaming", null, "ENTERTAINMENT", pending);

    public Task<LinkSession> StartLinkAsync(CancellationToken stop) => Task.FromResult(Session());

    public Task<LinkSession> StartReconnectAsync(SecretBytes access, CancellationToken stop)
    {
        Reconnects++;
        return Task.FromResult(Session());
    }

    /// <summary>While these are not finished, the person is still in the browser, or Plaid has yet to answer the exchange.</summary>
    public Task LinkWaitsFor { get; set; } = Task.CompletedTask;
    public Task ExchangeWaitsFor { get; set; } = Task.CompletedTask;

    public async Task<LinkProgress> CheckLinkAsync(LinkSession session, CancellationToken stop)
    {
        await LinkWaitsFor.WaitAsync(stop);
        if (CheckFailsOnceWith is { } problem)
        {
            CheckFailsOnceWith = null;
            throw new ProviderException(problem, "synthetic");
        }
        return Progress.TryDequeue(out LinkProgress? scripted) && scripted is not null
            ? scripted
            : new LinkProgress(LinkState.Finished, new LinkedLogin(Secret(Canary.PublicToken), InstitutionId, "Synthetic Bank", Accounts));
    }

    public async Task<NewAccess> ExchangeAsync(SecretBytes publicToken, CancellationToken stop)
    {
        Exchanges++;
        await ExchangeWaitsFor.WaitAsync(stop);
        return ExchangeFailsWith is { } problem
            ? throw new ProviderException(problem, "synthetic")
            : new NewAccess("item" + ++_items, Secret(Canary.Token));
    }

    public Task<ConnectionDetails> GetConnectionAsync(SecretBytes access, CancellationToken stop) =>
        Task.FromResult(new ConnectionDetails(InstitutionId, "Synthetic Bank", Accounts));

    public Task<ChangePage> GetChangesAsync(SecretBytes access, string? cursor, CancellationToken stop) =>
        Task.FromResult(Changes(cursor));

    /// <summary>What happens on each removal, in order; null is success.</summary>
    public Queue<ProviderProblem?> Removals { get; } = new();
    public int Removed { get; private set; }

    public Task RemoveAsync(SecretBytes access, CancellationToken stop)
    {
        if (Removals.TryDequeue(out ProviderProblem? problem) && problem is { } p)
            throw new ProviderException(p, "synthetic");
        Removed++;
        return Task.CompletedTask;
    }

    private static LinkSession Session() => new(Secret(Canary.Token), new Uri("https://secure.plaid.com/link/synthetic"));

    private static SecretBytes Secret(string value) => SecretBytes.TakeFrom(value.ToCharArray());
}

internal sealed class MemorySecrets : ISecretStore
{
    public Dictionary<string, string> Stored { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Broken { get; set; }

    public void Write(SecretName name, SecretBytes secret)
    {
        if (Broken)
            throw new LeakFindrException("The credential store is unavailable.");
        // Latin-1 keeps any byte, since a key is not text.
        Stored[name.Value] = Encoding.Latin1.GetString(secret.Span);
    }

    public SecretBytes? Read(SecretName name) =>
        Stored.TryGetValue(name.Value, out string? value) ? SecretBytes.CopyFrom(Encoding.Latin1.GetBytes(value)) : null;

    public bool Delete(SecretName name) => Stored.Remove(name.Value);

    public IReadOnlyList<SecretName> List() => [.. Stored.Keys.Select(k => new SecretName(k))];
}

internal sealed class MemoryData : IDataStore
{
    public AppData Stored { get; set; } = AppData.Empty;

    public bool Broken { get; set; }

    public bool Unreadable { get; set; }

    public bool Deleted { get; private set; }

    public void Delete()
    {
        Deleted = true;
        Unreadable = false;
        Stored = AppData.Empty;
    }

    public AppData Load() => Unreadable ? throw new LeakFindrException("The data is damaged.") : Stored;

    public void Save(AppData data) => Stored = Broken ? throw new LeakFindrException("The disk is full.") : data;
}

internal sealed class MemoryFiles : LeakFindr.Core.Files.IUserFiles
{
    public Dictionary<string, string> Stored { get; } = [];

    public string Read(string path) => Stored[path];

    public string WriteNew(string path, string content)
    {
        Stored.Add(path, content);
        return path;
    }
}

internal sealed class MemoryCounter : IConnectionCounter
{
    public int Used { get; set; }

    public int Read() => Used;

    public void Write(int used) => Used = used;
}

internal sealed class FakeBrowser : IBrowser
{
    public List<Uri> Opened { get; } = [];

    public void Open(Uri page) => Opened.Add(page);
}

/// <summary>A clock on which every wait is over at once, and has taken as long as it should.</summary>
internal sealed class InstantTime : TimeProvider
{
    private long _ticks = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc).Ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public override DateTimeOffset GetUtcNow() => new(GetTimestamp(), TimeSpan.Zero);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime > TimeSpan.Zero)
            Interlocked.Add(ref _ticks, dueTime.Ticks);
        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new NoTimer();
    }

    private sealed class NoTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

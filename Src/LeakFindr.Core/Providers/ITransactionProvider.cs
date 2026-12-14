using LeakFindr.Core.Data;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Providers;

/// <summary>A source of bank data. Read-only: nothing here can move money.</summary>
public interface ITransactionProvider
{
    /// <summary>Starts linking a login. Costs nothing until <see cref="ExchangeAsync"/>.</summary>
    Task<LinkSession> StartLinkAsync(CancellationToken stop);

    /// <summary>Starts renewing an existing connection. Never uses up a new one.</summary>
    Task<LinkSession> StartReconnectAsync(SecretBytes access, CancellationToken stop);

    /// <summary>Asks how the person is getting on in the browser.</summary>
    Task<LinkProgress> CheckLinkAsync(LinkSession session, CancellationToken stop);

    /// <summary>Turns a finished link into lasting access. On Plaid's trial this uses up a connection for good.</summary>
    Task<NewAccess> ExchangeAsync(SecretBytes publicToken, CancellationToken stop);

    Task<ConnectionDetails> GetConnectionAsync(SecretBytes access, CancellationToken stop);

    /// <summary>One page of what changed since a cursor (null: everything).</summary>
    Task<ChangePage> GetChangesAsync(SecretBytes access, string? cursor, CancellationToken stop);

    /// <summary>Ends access for good. On Plaid's trial this does not give the connection back.</summary>
    Task RemoveAsync(SecretBytes access, CancellationToken stop);
}

/// <param name="Page">The provider's own page, where the person signs in. The app never sees bank credentials.</param>
public sealed record LinkSession(SecretBytes Token, Uri Page) : IDisposable
{
    public void Dispose() => Token.Dispose();
}

public enum LinkState
{
    Waiting,
    Finished,

    /// <summary>The person closed the page without finishing.</summary>
    Abandoned,
}

/// <param name="Login">What was linked; null while waiting, when abandoned, and when reconnecting.</param>
public sealed record LinkProgress(LinkState State, LinkedLogin? Login = null);

/// <summary>A login that was linked but not yet paid for with a connection.</summary>
public sealed record LinkedLogin(
    SecretBytes PublicToken,
    string InstitutionId,
    string InstitutionName,
    IReadOnlyList<ProviderAccount> Accounts) : IDisposable
{
    public void Dispose() => PublicToken.Dispose();
}

public sealed record NewAccess(string ConnectionId, SecretBytes Token) : IDisposable
{
    public void Dispose() => Token.Dispose();
}

public sealed record ConnectionDetails(string InstitutionId, string? InstitutionName, IReadOnlyList<ProviderAccount> Accounts);

/// <param name="Ready">False while the provider is still collecting the first transactions.</param>
public sealed record ChangePage(
    IReadOnlyList<Transaction> AddedOrModified,
    IReadOnlyList<string> Removed,
    IReadOnlyList<ProviderAccount> Accounts,
    string? NextCursor,
    bool HasMore,
    bool Ready);

public enum ProviderProblem
{
    /// <summary>The provider answered and refused, so nothing happened.</summary>
    Refused,

    /// <summary>No usable answer: whether the request took effect is unknown.</summary>
    NoAnswer,

    /// <summary>The bank wants the person to sign in again.</summary>
    NeedsReconnect,

    /// <summary>The data changed while it was being read: start again from the first cursor.</summary>
    RestartSync,

    /// <summary>The provider no longer knows this connection: access has already ended.</summary>
    AlreadyGone,
}

public sealed class ProviderException(ProviderProblem problem, string message) : LeakFindrException(message)
{
    public ProviderProblem Problem { get; } = problem;
}

/// <summary>Opens the provider's page in the person's own browser.</summary>
public interface IBrowser
{
    void Open(Uri page);
}

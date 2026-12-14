namespace LeakFindr.Core.Data;

/// <summary>One login at one institution. On Plaid's trial each one uses up one of ten, for good.</summary>
/// <param name="Cursor">How far syncing got, or null before the first sync.</param>
public sealed record Connection(
    string Id,
    string InstitutionId,
    string InstitutionName,
    DateTimeOffset ConnectedAt,
    string? Cursor = null,
    bool NeedsReconnect = false);

/// <param name="LastFour">The end of the account number as the provider gives it; the full number is never fetched.</param>
public sealed record Account(
    string Id,
    string ConnectionId,
    string Name,
    string Type,
    string LastFour);

/// <param name="Amount">Positive is money out, negative is money in.</param>
public sealed record Transaction(
    string Id,
    string AccountId,
    DateOnly Date,
    decimal Amount,
    string Currency,
    string Description,
    string? Merchant,
    string? MerchantId,
    string? Category,
    bool Pending,
    string? DetailedCategory = null);

/// <summary>Everything kept on disk, encrypted. No secrets: those are in the credential store.</summary>
public sealed record AppData(
    IReadOnlyList<Connection> Connections,
    IReadOnlyList<Account> Accounts,
    IReadOnlyList<Transaction> Transactions)
{
    /// <summary>The "connection" of imported accounts, which have none. It is no <see cref="Connection"/>, so it is never counted as one.</summary>
    public const string ImportPrefix = "import/";

    public static AppData Empty { get; } = new([], [], []);

    public string InstitutionOf(Account account) => account.ConnectionId == ImportPrefix
        ? "Imported"
        : Connections.FirstOrDefault(c => c.Id == account.ConnectionId)?.InstitutionName ?? "Unknown";

    public AppData WithConnection(Connection connection) =>
        this with { Connections = [.. Connections.Where(c => c.Id != connection.Id), connection] };

    public AppData WithAccounts(string connectionId, IEnumerable<ProviderAccount> accounts)
    {
        Account[] fresh = [.. accounts.Select(a => new Account(a.Id, connectionId, a.Name, a.Type, a.LastFour))];
        HashSet<string> ids = [.. fresh.Select(a => a.Id)];
        return this with { Accounts = [.. Accounts.Where(a => !ids.Contains(a.Id)), .. fresh] };
    }

    public AppData WithoutTransactionsOf(string connectionId)
    {
        HashSet<string> accounts = [.. Accounts.Where(a => a.ConnectionId == connectionId).Select(a => a.Id)];
        return this with { Transactions = [.. Transactions.Where(t => !accounts.Contains(t.AccountId))] };
    }

    /// <summary>Applies what changed since the last sync. Applying the same change twice does no harm.</summary>
    public AppData WithChanges(IReadOnlyCollection<Transaction> addedOrModified, IReadOnlyCollection<string> removed)
    {
        // The last one wins: a transaction can be added and modified within one sync.
        Dictionary<string, Transaction> fresh = [];
        foreach (Transaction transaction in addedOrModified)
            fresh[transaction.Id] = transaction;
        foreach (string id in removed)
            fresh.Remove(id);
        HashSet<string> gone = [.. removed];
        return this with
        {
            Transactions = [.. Transactions.Where(t => !gone.Contains(t.Id) && !fresh.ContainsKey(t.Id)), .. fresh.Values],
        };
    }
}

/// <summary>An account as a provider describes it.</summary>
public sealed record ProviderAccount(string Id, string Name, string Type, string LastFour);

/// <summary>The encrypted local data.</summary>
public interface IDataStore
{
    AppData Load();

    void Save(AppData data);

    /// <summary>Deletes everything on file.</summary>
    void Delete();
}

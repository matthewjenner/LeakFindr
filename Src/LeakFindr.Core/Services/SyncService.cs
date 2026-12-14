using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Services;

public enum SyncState
{
    Done,

    /// <summary>The provider is still collecting the first transactions; sync again in a few minutes.</summary>
    StillPreparing,
    NeedsReconnect,
    Failed,
}

/// <summary>How one connection's sync went, ready to show.</summary>
public sealed record SyncResult(string Institution, SyncState State, int Changed = 0, int Removed = 0, string? Problem = null);

/// <summary>Fetches what changed at every connection. One that fails does not stop the others.</summary>
public sealed class SyncService(ITransactionProvider provider, ISecretStore secrets, IDataStore data, TimeProvider time)
{
    private const int MaxRestarts = 3;

    public Task<IReadOnlyList<SyncResult>> SyncAsync(CancellationToken stop) => SyncAsync(everything: false, stop);

    /// <param name="everything">Read all transactions again instead of only what changed. Uses no connection.</param>
    public async Task<IReadOnlyList<SyncResult>> SyncAsync(bool everything, CancellationToken stop)
    {
        await AdoptOrphansAsync(stop);
        var results = new List<SyncResult>();
        foreach (Connection connection in data.Load().Connections)
            results.Add(await SyncAsync(connection, everything, stop));
        return results;
    }

    private async Task<SyncResult> SyncAsync(Connection connection, bool everything, CancellationToken stop)
    {
        string institution = Redactor.Redact(connection.InstitutionName);
        try
        {
            using SecretBytes access = secrets.Read(SecretNames.Access(connection.Id))
                ?? throw new LeakFindrException("Its access token is missing from the credential store.");
            Changes changes = await ReadAsync(access, everything ? null : connection.Cursor, stop);
            AppData before = data.Load();
            // The old ones go only now that the new ones are here, and not if the provider has none ready.
            if (everything && changes.AddedOrModified.Count > 0)
                before = before.WithoutTransactionsOf(connection.Id);
            // Cursor and transactions are saved together, so a crash can only mean reading the same changes again.
            data.Save(before
                .WithAccounts(connection.Id, changes.Accounts)
                .WithChanges(changes.AddedOrModified, changes.Removed)
                .WithConnection(connection with { Cursor = changes.Cursor, NeedsReconnect = false }));
            return new SyncResult(
                institution, changes.Ready ? SyncState.Done : SyncState.StillPreparing, changes.AddedOrModified.Count, changes.Removed.Count);
        }
        catch (ProviderException e) when (e.Problem == ProviderProblem.NeedsReconnect)
        {
            data.Save(data.Load().WithConnection(connection with { NeedsReconnect = true }));
            return new SyncResult(institution, SyncState.NeedsReconnect);
        }
        catch (LeakFindrException e)
        {
            return new SyncResult(institution, SyncState.Failed, Problem: SafeError.ForUser(e));
        }
    }

    private async Task<Changes> ReadAsync(SecretBytes access, string? from, CancellationToken stop)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var changes = new Changes { Cursor = from };
                ChangePage page;
                do
                {
                    page = await provider.GetChangesAsync(access, changes.Cursor, stop);
                    changes.AddedOrModified.AddRange(page.AddedOrModified);
                    changes.Removed.AddRange(page.Removed);
                    changes.Accounts.AddRange(page.Accounts);
                    changes.Cursor = page.NextCursor;
                    changes.Ready = page.Ready;
                }
                while (page.HasMore);
                return changes;
            }
            catch (ProviderException e) when (e.Problem == ProviderProblem.RestartSync && attempt < MaxRestarts)
            {
                // Pages read so far may not fit together: drop them and start from the first cursor.
            }
        }
    }

    /// <summary>
    /// An access token with no connection on file was paid for but not recorded (a crash right after linking). It is put
    /// back on file, because linking again would use up another connection.
    /// </summary>
    private async Task AdoptOrphansAsync(CancellationToken stop)
    {
        HashSet<string> known = [.. data.Load().Connections.Select(c => c.Id)];
        foreach (string id in secrets.List().Select(SecretNames.ConnectionOf).OfType<string>().Where(id => !known.Contains(id)))
        {
            using SecretBytes? access = secrets.Read(SecretNames.Access(id));
            if (access is null)
                continue;
            try
            {
                ConnectionDetails details = await provider.GetConnectionAsync(access, stop);
                var connection = new Connection(id, details.InstitutionId, details.InstitutionName ?? "Recovered connection", time.GetUtcNow());
                data.Save(data.Load().WithConnection(connection).WithAccounts(id, details.Accounts));
            }
            catch (ProviderException)
            {
                // Tried again at the next sync; the token stays where it is.
            }
        }
    }

    private sealed class Changes
    {
        public List<Transaction> AddedOrModified { get; } = [];
        public List<string> Removed { get; } = [];
        public List<ProviderAccount> Accounts { get; } = [];
        public string? Cursor { get; set; }
        public bool Ready { get; set; }
    }
}

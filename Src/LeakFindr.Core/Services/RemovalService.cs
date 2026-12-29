using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Services;

public enum Revocation
{
    /// <summary>Plaid confirmed that access has ended.</summary>
    Revoked,

    /// <summary>An imported account: there was no access to end.</summary>
    NotNeeded,

    /// <summary>The access token was missing, so Plaid could not be told. Access may still exist at Plaid.</summary>
    TokenMissing,
}

/// <summary>What was removed, ready to show.</summary>
public sealed record Removed(string Name, int Accounts, int Transactions, Revocation Revocation)
{
    public string Describe() => $"Removed {Name}: {Accounts} accounts and {Transactions} transactions." + Revocation switch
    {
        Revocation.Revoked => " Plaid's access has ended.",
        Revocation.TokenMissing => " Its access token was missing, so Plaid could NOT be told: end its access in Plaid's dashboard or at the bank.",
        _ => "",
    };
}

/// <param name="NotRevoked">Connections Plaid could not be told to end. They are kept, so that it can be tried again.</param>
public sealed record WipeResult(IReadOnlyList<Removed> Removed, IReadOnlyList<string> NotRevoked, int SecretsDeleted)
{
    public bool Complete => NotRevoked.Count == 0;
}

/// <summary>
/// Ends access and deletes data, in this order: first Plaid is told to revoke access, and only then are the token and
/// the data deleted. The other way around, access could live on with no token left to end it.
/// </summary>
/// <remarks>The count of used trial connections stays, because Plaid does not give any back.</remarks>
public sealed class RemovalService(ITransactionProvider provider, ISecretStore secrets, IDataStore data, TrialBudget budget)
{
    /// <param name="id">A connection's id, or an imported account's.</param>
    public async Task<Removed> DisconnectAsync(string id, CancellationToken stop)
    {
        AppData stored = data.Load();
        if (stored.Connections.SingleOrDefault(c => c.Id == id) is { } connection)
        {
            budget.KeepAtLeast(stored.Connections.Count);
            return Delete(id, connection.InstitutionName, a => a.ConnectionId == id, await RevokeAsync(id, stop));
        }
        if (stored.Accounts.SingleOrDefault(a => a.Id == id && a.ConnectionId == AppData.ImportPrefix) is { } imported)
            return Delete(id, imported.Name, a => a.Id == id, Revocation.NotNeeded);
        throw new LeakFindrException("That is not on file.");
    }

    /// <summary>Revokes every connection, then deletes all data and secrets. What cannot be revoked is kept.</summary>
    public async Task<WipeResult> WipeAsync(CancellationToken stop)
    {
        // Damaged data must not stand in the way of deleting it, or of revoking access.
        AppData? stored = LoadIfReadable();
        Dictionary<string, string> names = (stored ?? AppData.Empty).Connections.ToDictionary(c => c.Id, c => c.InstitutionName);
        // By token as well: one without a connection on file still gives access.
        string[] ids = [.. names.Keys.Union(secrets.List().Select(SecretNames.ConnectionOf).OfType<string>(), StringComparer.OrdinalIgnoreCase)];
        budget.KeepAtLeast(ids.Length);

        var removed = new List<Removed>();
        var notRevoked = new List<string>();
        foreach (string id in ids)
        {
            string name = names.GetValueOrDefault(id, "A connection that was not on file");
            try
            {
                Revocation revocation = await RevokeAsync(id, stop);
                removed.Add(stored is null
                    ? new Removed(Redactor.Redact(name), 0, 0, revocation)
                    : Delete(id, name, a => a.ConnectionId == id, revocation));
            }
            catch (LeakFindrException e)
            {
                notRevoked.Add(Redactor.Redact(name) + ": " + SafeError.ForUser(e));
            }
        }
        foreach (Account imported in (stored ?? AppData.Empty).Accounts.Where(a => a.ConnectionId == AppData.ImportPrefix))
            removed.Add(Delete(imported.Id, imported.Name, a => a.Id == imported.Id, Revocation.NotNeeded));

        // Trying again needs the remaining tokens and the API keys, and the remaining data needs its key.
        if (notRevoked.Count > 0)
            return new WipeResult(removed, notRevoked, 0);
        data.Delete();
        return new WipeResult(removed, notRevoked, secrets.List().Count(secrets.Delete));
    }

    private async Task<Revocation> RevokeAsync(string connectionId, CancellationToken stop)
    {
        using SecretBytes? access = secrets.Read(SecretNames.Access(connectionId));
        if (access is null)
            return Revocation.TokenMissing;
        try
        {
            await provider.RemoveAsync(access, stop);
        }
        catch (ProviderException e) when (e.Problem == ProviderProblem.AlreadyGone)
        {
            // An earlier try got this far.
        }
        secrets.Delete(SecretNames.Access(connectionId));
        return Revocation.Revoked;
    }

    private AppData? LoadIfReadable()
    {
        try
        {
            return data.Load();
        }
        catch (LeakFindrException)
        {
            return null;
        }
    }

    private Removed Delete(string id, string name, Func<Account, bool> belongs, Revocation revocation)
    {
        AppData before = data.Load();
        HashSet<string> accounts = [.. before.Accounts.Where(belongs).Select(a => a.Id)];
        AppData after = before with
        {
            Connections = [.. before.Connections.Where(c => c.Id != id)],
            Accounts = [.. before.Accounts.Where(a => !accounts.Contains(a.Id))],
            Transactions = [.. before.Transactions.Where(t => !accounts.Contains(t.AccountId))],
        };
        data.Save(after);
        return new Removed(Redactor.Redact(name), accounts.Count, before.Transactions.Count - after.Transactions.Count, revocation);
    }
}

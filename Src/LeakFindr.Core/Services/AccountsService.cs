using LeakFindr.Core.Data;
using LeakFindr.Core.Redaction;

namespace LeakFindr.Core.Services;

/// <summary>An account, ready to show.</summary>
public sealed record AccountView(string Institution, string Name, string Type, string LastFour)
{
    internal static AccountView From(ProviderAccount account, string institution) =>
        Create(institution, account.Name, account.Type, account.LastFour);

    internal static AccountView Create(string institution, string name, string type, string lastFour) =>
        new(
            Redactor.Redact(institution),
            Redactor.Redact(name),
            Redactor.Redact(type),
            lastFour.Length == 0 ? "" : "..." + lastFour[^Math.Min(4, lastFour.Length)..]);
}

/// <summary>A connection, ready to show.</summary>
public sealed record ConnectionView(string Id, string Institution, DateTimeOffset ConnectedAt, int Accounts, bool NeedsReconnect);

public sealed record RemovableView(string Id, string Name, bool Imported);

public sealed class AccountsService(IDataStore data)
{
    public IReadOnlyList<AccountView> List()
    {
        AppData stored = data.Load();
        return [.. stored.Accounts
            .Select(a => AccountView.Create(stored.InstitutionOf(a), a.Name, a.Type, a.LastFour))
            .OrderBy(a => a.Institution, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>What can be disconnected: every connection, and every imported account.</summary>
    public IReadOnlyList<RemovableView> Removable() =>
    [
        .. Connections().Select(c => new RemovableView(c.Id, c.Institution, Imported: false)),
        .. data.Load().Accounts
            .Where(a => a.ConnectionId == AppData.ImportPrefix)
            .Select(a => new RemovableView(a.Id, Redactor.Redact(a.Name), Imported: true)),
    ];

    public IReadOnlyList<ConnectionView> Connections()
    {
        AppData stored = data.Load();
        return [.. stored.Connections
            .Select(c => new ConnectionView(
                c.Id, Redactor.Redact(c.InstitutionName), c.ConnectedAt, stored.Accounts.Count(a => a.ConnectionId == c.Id), c.NeedsReconnect))
            .OrderBy(c => c.Institution, StringComparer.OrdinalIgnoreCase)];
    }
}

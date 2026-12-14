using System.Globalization;
using System.Text;
using LeakFindr.Core.Data;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Reports;

namespace LeakFindr.Core.Files;

/// <summary>The files a person points at, for import and export.</summary>
public interface IUserFiles
{
    string Read(string path);

    /// <summary>
    /// Writes a new file and returns its full path. Refuses to replace a file, and to write inside a git repository.
    /// </summary>
    string WriteNew(string path, string content);
}

public sealed record ImportResult(string Account, int Added, int AlreadyThere);

/// <summary>Adds an account that Plaid does not cover from its exported CSV. Uses up no connection.</summary>
public sealed class ImportService(IDataStore data, IUserFiles files)
{
    public const string DefaultAccount = "Apple Card";

    public ImportResult Import(string path, string account = DefaultAccount)
    {
        account = account.Trim();
        if (account.Length is 0 or > 50)
            throw new LeakFindrException("The account's name must have 1 to 50 characters.");
        string id = AppData.ImportPrefix + account.ToUpperInvariant();
        List<Transaction> read = CardStatement.Read(files.Read(path), id);

        AppData before = data.Load();
        HashSet<string> known = [.. before.Transactions.Select(t => t.Id)];
        Transaction[] added = [.. read.Where(t => !known.Contains(t.Id))];
        data.Save((before with
        {
            Accounts = [.. before.Accounts.Where(a => a.Id != id), new Account(id, AppData.ImportPrefix, account, "imported", "")],
        }).WithChanges(added, []));
        return new ImportResult(Redactor.Redact(account), added.Length, read.Count - added.Length);
    }
}

/// <param name="Path">Where the file is, without the user's folder name.</param>
public sealed record ExportResult(string Path, int Rows);

/// <summary>Writes the transactions to a CSV file, unencrypted. Only ever on request.</summary>
public sealed class ExportService(IDataStore data, IUserFiles files, TimeProvider time)
{
    /// <summary>What a front end must show, and have accepted, before calling <see cref="Export"/>.</summary>
    public const string Warning =
        "The file will NOT be encrypted. Anyone who can read it, including backup and cloud-sync programs, can see your transactions.";

    /// <param name="accepted">The person has seen <see cref="Warning"/> and agreed.</param>
    public ExportResult Export(string path, int days, bool accepted)
    {
        if (!accepted)
            throw new LeakFindrException("Nothing was exported: the warning was not accepted.");
        if (days is < 1 or > ReportService.MaxDays)
            throw new LeakFindrException($"The number of days must be between 1 and {ReportService.MaxDays}.");
        // Always this extension: it is what git and the guard against Claude reading exports look for.
        if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new LeakFindrException("The file's name must end in .csv.");

        AppData stored = data.Load();
        DateOnly from = DateOnly.FromDateTime(time.GetLocalNow().DateTime).AddDays(-days + 1);
        Dictionary<string, Account> accounts = stored.Accounts.ToDictionary(a => a.Id);
        Transaction[] rows = [.. stored.Transactions.Where(t => t.Date >= from).OrderByDescending(t => t.Date).ThenBy(t => t.Id, StringComparer.Ordinal)];

        var text = new StringBuilder(Csv.Line("Date", "Institution", "Account", "Number", "Merchant", "Description", "Category", "Amount", "Currency", "Pending"));
        foreach (Transaction t in rows)
        {
            Account? account = accounts.GetValueOrDefault(t.AccountId);
            text.Append(Csv.Line(
                t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Text(account is null ? "Unknown" : stored.InstitutionOf(account)),
                Text(account?.Name ?? "Unknown"),
                account is null or { LastFour: "" } ? "" : "..." + account.LastFour,
                Text(Spending.MerchantName(t)),
                Text(t.Description),
                Text(Spending.CategoryName(t.Category)),
                t.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                Text(t.Currency),
                t.Pending ? "yes" : "no"));
        }
        return new ExportResult(Redactor.Redact(files.WriteNew(path, text.ToString())), rows.Length);
    }

    private static string Text(string value) => Csv.Safe(Redactor.Redact(value));
}

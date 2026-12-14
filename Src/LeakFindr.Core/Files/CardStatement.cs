using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LeakFindr.Core.Data;
using LeakFindr.Core.Reports;

namespace LeakFindr.Core.Files;

/// <summary>
/// Reads a card's exported CSV, made for Apple Card. Columns are found by name, so their order does not matter, and
/// the Type column tells which sign means money out. A file that does not fit is refused, not guessed at.
/// </summary>
internal static class CardStatement
{
    private static readonly string[] DateFormats = ["MM/dd/yyyy", "M/d/yyyy", "yyyy-MM-dd"];

    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Restaurants"] = "FOOD_AND_DRINK",
        ["Grocery"] = "FOOD_AND_DRINK",
        ["Food & Drink"] = "FOOD_AND_DRINK",
        ["Alcohol"] = "FOOD_AND_DRINK",
        ["Gas"] = "TRANSPORTATION",
        ["Transportation"] = "TRANSPORTATION",
        ["Airlines"] = "TRAVEL",
        ["Hotels"] = "TRAVEL",
        ["Travel"] = "TRAVEL",
        ["Entertainment"] = "ENTERTAINMENT",
        ["Medical"] = "MEDICAL",
        ["Health"] = "MEDICAL",
        ["Shopping"] = "GENERAL_MERCHANDISE",
        ["Installment"] = "GENERAL_MERCHANDISE",
        ["Services"] = "GENERAL_SERVICES",
        ["Utilities"] = "RENT_AND_UTILITIES",
        ["Interest"] = "BANK_FEES",
    };

    public static List<Transaction> Read(string text, string accountId)
    {
        List<string[]> rows = Csv.Read(text);
        if (rows.Count == 0)
            throw new LeakFindrException("The file is empty.");
        string[] header = [.. rows[0].Select(h => h.Trim())];
        int date = Column(header, "Transaction Date", "Date");
        int description = Column(header, "Description");
        int type = Column(header, "Type", "Transaction Type");
        int amount = Column(header, "Amount (USD)", "Amount");
        int merchant = Find(header, "Merchant");
        int category = Find(header, "Category");

        var read = new List<(string Type, decimal Amount, Func<decimal, Transaction> Create)>();
        for (int i = 1; i < rows.Count; i++)
        {
            string[] row = rows[i];
            // Errors name the row, never what is in it.
            if (row.Length != header.Length)
                throw new LeakFindrException($"Row {i + 1} has {row.Length} values instead of {header.Length}. Nothing was imported.");
            if (!DateOnly.TryParseExact(row[date].Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly on))
                throw new LeakFindrException($"Row {i + 1} has a date LeakFindr does not understand. Nothing was imported.");
            if (!decimal.TryParse(
                    row[amount].Replace("$", "").Trim(),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands | NumberStyles.AllowParentheses,
                    CultureInfo.InvariantCulture,
                    out decimal value))
                throw new LeakFindrException($"Row {i + 1} has an amount LeakFindr does not understand. Nothing was imported.");

            string kind = row[type].Trim();
            string what = row[description].Trim();
            string? who = merchant >= 0 && row[merchant].Trim() is { Length: > 0 } name ? name : null;
            (string primary, string? detailed) = kind.Equals("Payment", StringComparison.OrdinalIgnoreCase)
                ? (Spending.LoanPayments, Spending.CardPayment)
                : (Categories.GetValueOrDefault(category >= 0 ? row[category].Trim() : "", Spending.Other), null);
            read.Add((kind, value, signed => new Transaction("", accountId, on, signed, "USD", what, who, null, primary, false, detailed)));
        }

        int sign = SignOfPurchases(read.Select(r => (r.Type, r.Amount)));
        return WithIds(read.Select(r => r.Create(sign * r.Amount)), accountId);
    }

    /// <summary>1 when purchases are positive in the file, -1 when they are negative. Here, money out is positive.</summary>
    private static int SignOfPurchases(IEnumerable<(string Type, decimal Amount)> rows)
    {
        decimal[] purchases = [.. rows.Where(r => r.Type.Equals("Purchase", StringComparison.OrdinalIgnoreCase)).Select(r => r.Amount)];
        if (purchases.Length == 0)
            throw new LeakFindrException("The file has no rows of the type Purchase, so LeakFindr cannot tell money out from money in. Nothing was imported.");
        return purchases.Count(a => a > 0) >= purchases.Count(a => a < 0) ? 1 : -1;
    }

    /// <summary>
    /// The same row gets the same id in every export, so importing overlapping files adds nothing twice. Equal rows
    /// within one file are numbered: two coffees on one day are two purchases.
    /// </summary>
    private static List<Transaction> WithIds(IEnumerable<Transaction> transactions, string accountId)
    {
        var seen = new Dictionary<string, int>();
        var result = new List<Transaction>();
        foreach (Transaction t in transactions)
        {
            string content = string.Create(CultureInfo.InvariantCulture, $"{accountId}\n{t.Date:yyyy-MM-dd}\n{t.Amount:0.00}\n{t.Description}");
            int number = seen[content] = seen.GetValueOrDefault(content) + 1;
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(content + "\n" + number.ToString(CultureInfo.InvariantCulture)));
            result.Add(t with { Id = "import/" + Convert.ToHexString(hash.AsSpan(0, 16)) });
        }
        return result;
    }

    private static int Column(string[] header, params string[] names)
    {
        int found = Find(header, names);
        return found >= 0 ? found : throw new LeakFindrException($"The file has no column named \"{names[0]}\". Nothing was imported.");
    }

    private static int Find(string[] header, params string[] names) =>
        names.Select(name => Array.FindIndex(header, h => h.Equals(name, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(i => i >= 0, -1);
}

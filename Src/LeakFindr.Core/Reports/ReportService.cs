using LeakFindr.Core.Data;
using LeakFindr.Core.Redaction;

namespace LeakFindr.Core.Reports;

public sealed record MerchantTotal(string Merchant, int Times, decimal Total);

/// <param name="PerMonth">One total for each of the report's months.</param>
public sealed record CategoryTotals(string Category, IReadOnlyList<decimal> PerMonth, decimal Total);

public sealed record Purchase(DateOnly Date, string Merchant, string Category, string Account, decimal Amount);

/// <summary>Where the money went, ready to show.</summary>
/// <param name="Recurring">Looked for in everything on file, not just the period: a yearly charge needs years.</param>
/// <param name="Stopped">Recurring charges that seem to have ended.</param>
/// <param name="Months">The first day of each month. The first month is complete, so it can start before the period.</param>
/// <param name="NotCounted">Transfers between own accounts and card payments, left out so that nothing counts twice.</param>
/// <param name="OtherCurrencies">Transactions left out because they are not in US dollars.</param>
public sealed record Report(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<RecurringCharge> Recurring,
    decimal RecurringPerMonth,
    decimal RecurringPerYear,
    IReadOnlyList<RecurringCharge> Stopped,
    IReadOnlyList<MerchantTotal> TopMerchants,
    IReadOnlyList<DateOnly> Months,
    IReadOnlyList<CategoryTotals> Categories,
    IReadOnlyList<decimal> MonthTotals,
    IReadOnlyList<Purchase> BiggestOneOffs,
    decimal NotCounted,
    int NotCountedTimes,
    int OtherCurrencies)
{
    /// <summary>All spending in <see cref="Months"/>.</summary>
    public decimal Total => MonthTotals.Sum();
}

public sealed class ReportService(IDataStore data, TimeProvider time)
{
    public const int DefaultDays = 120;
    public const int MaxDays = 730;

    private const string Currency = "USD";
    private const int ListLength = 10;

    public Report Create(int days = DefaultDays)
    {
        if (days is < 1 or > MaxDays)
            throw new LeakFindrException($"The number of days must be between 1 and {MaxDays}.");
        AppData stored = data.Load();
        DateOnly today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        DateOnly from = today.AddDays(-days + 1);

        Transaction[] dollars = [.. stored.Transactions.Where(t => t.Currency == Currency && t.Date <= today)];
        HashSet<string> creditCards = [.. stored.Accounts.Where(a => a.Type == "credit card").Select(a => a.Id)];
        bool IsMovement(Transaction t) => Spending.IsMovement(t, creditCards.Contains(t.AccountId));
        Transaction[] spending = [.. dollars.Where(t => !IsMovement(t) && !Spending.IsIncome(t))];
        Transaction[] period = [.. spending.Where(t => t.Date >= from)];

        IReadOnlyList<RecurringCharge> recurring = RecurringDetector.Find(spending, today);
        RecurringCharge[] active = [.. recurring.Where(r => r.Active)];
        HashSet<string> recurringIds = [.. recurring.SelectMany(r => r.TransactionIds)];
        Transaction[] movements = [.. dollars.Where(t => t.Date >= from && IsMovement(t) && t.Amount > 0)];

        DateOnly[] months = [.. MonthsBetween(from, today)];
        Transaction[] inMonths = [.. spending.Where(t => t.Date >= months[0])];

        return new Report(
            from,
            today,
            active,
            active.Sum(r => r.PerMonth),
            active.Sum(r => r.PerYear),
            [.. recurring.Where(r => !r.Active).OrderByDescending(r => r.Last)],
            TopMerchants(period),
            months,
            Categories(inMonths, months),
            [.. months.Select(m => inMonths.Where(t => MonthOf(t.Date) == m).Sum(t => t.Amount))],
            BiggestOneOffs(period.Where(t => !recurringIds.Contains(t.Id)), stored),
            movements.Sum(t => t.Amount),
            movements.Length,
            stored.Transactions.Count(t => t.Currency != Currency && t.Date >= from && t.Date <= today));
    }

    // Refunds are negative, so they lower what was spent at a merchant and in a category.
    private static MerchantTotal[] TopMerchants(IEnumerable<Transaction> period) =>
        [.. period
            .GroupBy(Spending.MerchantKey)
            .Select(g => new MerchantTotal(Redactor.Redact(Spending.MerchantName(g.MaxBy(t => t.Date)!)), g.Count(t => t.Amount > 0), g.Sum(t => t.Amount)))
            .Where(m => m.Total > 0)
            .OrderByDescending(m => m.Total)
            .Take(ListLength)];

    private static CategoryTotals[] Categories(Transaction[] spending, DateOnly[] months) =>
        [.. spending
            .GroupBy(t => Spending.CategoryName(t.Category))
            .Select(g => new CategoryTotals(
                Redactor.Redact(g.Key), [.. months.Select(m => g.Where(t => MonthOf(t.Date) == m).Sum(t => t.Amount))], g.Sum(t => t.Amount)))
            .OrderByDescending(c => c.Total)];

    private static Purchase[] BiggestOneOffs(IEnumerable<Transaction> oneOffs, AppData stored)
    {
        Dictionary<string, string> accounts = stored.Accounts.ToDictionary(a => a.Id, a => a.Name);
        return [.. oneOffs
            .Where(t => t.Amount > 0)
            .OrderByDescending(t => t.Amount)
            .Take(ListLength)
            .Select(t => new Purchase(
                t.Date,
                Redactor.Redact(Spending.MerchantName(t)),
                Redactor.Redact(Spending.CategoryName(t.Category)),
                Redactor.Redact(accounts.GetValueOrDefault(t.AccountId, "Unknown")),
                t.Amount))];
    }

    private static IEnumerable<DateOnly> MonthsBetween(DateOnly from, DateOnly to)
    {
        for (DateOnly month = MonthOf(from); month <= to; month = month.AddMonths(1))
            yield return month;
    }

    private static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);
}

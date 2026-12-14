using LeakFindr.Core.Data;
using LeakFindr.Core.Redaction;

namespace LeakFindr.Core.Reports;

public enum Cadence
{
    Weekly,
    EveryTwoWeeks,
    Monthly,
    Quarterly,
    TwiceAYear,
    Yearly,
}

/// <summary>A charge that comes back, ready to show.</summary>
/// <param name="Amount">The latest amount, or the recent average when it varies.</param>
/// <param name="PreviousAmount">What it cost before the last price change, if there was one.</param>
/// <param name="Varies">The amount differs each time, like a power bill.</param>
/// <param name="Certain">False when it was seen only twice, which may be chance.</param>
/// <param name="Active">False when the next charge is overdue, so it has probably ended.</param>
public sealed record RecurringCharge(
    string Merchant,
    Cadence Cadence,
    decimal Amount,
    decimal? PreviousAmount,
    bool Varies,
    bool Certain,
    bool Active,
    int Times,
    DateOnly Last,
    DateOnly NextExpected,
    decimal PerMonth,
    decimal PerYear)
{
    internal IReadOnlyList<string> TransactionIds { get; init; } = [];
}

/// <summary>Finds charges from one merchant, of similar amounts, at regular intervals.</summary>
public static class RecurringDetector
{
    /// <summary>Amounts this close together (the largest over the smallest) are one subscription, also after a price rise.</summary>
    private const decimal SimilarAmounts = 1.25m;

    /// <summary>Bills may vary this much and still be one bill, if they come like clockwork.</summary>
    private const decimal VaryingAmounts = 4m;

    private const double DaysPerYear = 365.25;

    // Ranges allow for weekends and for months of different lengths.
    private static readonly Rhythm[] Rhythms =
    [
        new(Cadence.Weekly, 7, 6, 8, 4),
        new(Cadence.EveryTwoWeeks, 14, 12, 16, 4),
        new(Cadence.Monthly, DaysPerYear / 12, 25, 36, 3),
        new(Cadence.Quarterly, DaysPerYear / 4, 82, 100, 3),
        new(Cadence.TwiceAYear, DaysPerYear / 2, 170, 195, 3),
        new(Cadence.Yearly, DaysPerYear, 350, 380, 2),
    ];

    /// <param name="charges">Posted money out, without movements between own accounts.</param>
    public static IReadOnlyList<RecurringCharge> Find(IEnumerable<Transaction> charges, DateOnly today) =>
        [.. charges
            .Where(t => t.Amount > 0 && !t.Pending)
            .GroupBy(Spending.MerchantKey)
            .SelectMany(merchant => SplitByAccount([.. merchant.OrderBy(t => t.Date)]))
            .SelectMany(merchant => FindIn(merchant, today))
            .OrderByDescending(r => r.PerMonth)];

    /// <summary>
    /// A subscription that moved to another card is still one; two cards charged on the same day are two.
    /// </summary>
    private static IEnumerable<List<Transaction>> SplitByAccount(List<Transaction> merchant)
    {
        bool together = merchant.GroupBy(t => t.Date).Any(day => day.Select(t => t.AccountId).Distinct().Count() > 1);
        return together ? merchant.GroupBy(t => t.AccountId).Select(account => account.ToList()) : [merchant];
    }

    private static IEnumerable<RecurringCharge> FindIn(List<Transaction> merchant, DateOnly today)
    {
        // One bill whose amount varies. Checked first, or parts of it would look like several subscriptions.
        decimal spread = merchant.Max(t => t.Amount) / merchant.Min(t => t.Amount);
        if (merchant.Count >= 4
            && spread <= VaryingAmounts
            && merchant.DistinctBy(t => t.Date).Count() == merchant.Count
            && FindRhythm(merchant, share: 0.9) is { Cadence: >= Cadence.Monthly } bill)
            return [Describe(merchant, bill, varies: spread > SimilarAmounts, today)];

        List<List<Transaction>> groups = GroupByAmount(merchant);
        var found = new List<RecurringCharge>();
        foreach (List<Transaction> group in groups)
        {
            // Two similar purchases a year apart mean little at a shop that is visited more often.
            if (FindRhythm(group, share: 0.75) is { } rhythm && (group.Count > 2 || groups.Count == 1))
            {
                found.Add(Describe(group, rhythm, varies: false, today));
                continue;
            }
            // Perhaps several subscriptions of nearly the same price, which only look regular one by one.
            foreach (IGrouping<decimal, Transaction> price in group.GroupBy(t => t.Amount).Where(p => p.Count() > 2))
            {
                List<Transaction> charges = [.. price];
                if (FindRhythm(charges, share: 0.75) is { } own)
                    found.Add(Describe(charges, own, varies: false, today));
            }
        }
        return found;
    }

    private static List<List<Transaction>> GroupByAmount(List<Transaction> merchant)
    {
        var groups = new List<List<Transaction>>();
        foreach (Transaction transaction in merchant.OrderBy(t => t.Amount))
        {
            if (groups.Count > 0 && transaction.Amount <= groups[^1][0].Amount * SimilarAmounts)
                groups[^1].Add(transaction);
            else
                groups.Add([transaction]);
        }
        return [.. groups.Select(g => g.OrderBy(t => t.Date).ToList())];
    }

    private static Rhythm? FindRhythm(List<Transaction> charges, double share)
    {
        DateOnly[] dates = [.. charges.Select(t => t.Date).Distinct().Order()];
        if (dates.Length < 2)
            return null;
        int[] gaps = [.. dates.Zip(dates.Skip(1), (a, b) => b.DayNumber - a.DayNumber)];
        int median = gaps.Order().ElementAt(gaps.Length / 2);
        Rhythm? rhythm = Rhythms.FirstOrDefault(r => r.Fits(median));
        if (rhythm is null || gaps.Count(rhythm.Fits) < share * gaps.Length)
            return null;
        if (dates.Length >= rhythm.MinTimes)
            return rhythm;
        // A new subscription has been charged only twice: believable when it is monthly and exactly the same amount.
        return rhythm.Cadence == Cadence.Monthly && charges.DistinctBy(t => t.Amount).Count() == 1 ? rhythm : null;
    }

    private static RecurringCharge Describe(List<Transaction> charges, Rhythm rhythm, bool varies, DateOnly today)
    {
        Transaction last = charges[^1];
        decimal amount = varies ? Math.Round(charges.TakeLast(6).Average(t => t.Amount), 2) : last.Amount;
        // With many different amounts there is no "price" that changed.
        decimal? previous = !varies && charges.DistinctBy(t => t.Amount).Count() <= 3
            ? charges.LastOrDefault(t => t.Amount != last.Amount)?.Amount
            : null;
        DateOnly next = last.Date.AddDays((int)Math.Round(rhythm.Days));
        int patience = Math.Max(5, (int)(rhythm.Days * 0.3));
        decimal perYear = amount * (decimal)(DaysPerYear / rhythm.Days);
        return new RecurringCharge(
            Redactor.Redact(Spending.MerchantName(last)),
            rhythm.Cadence,
            amount,
            previous,
            varies,
            Certain: charges.DistinctBy(t => t.Date).Count() > 2,
            Active: today <= next.AddDays(patience),
            charges.Count,
            last.Date,
            next,
            Math.Round(perYear / 12, 2),
            Math.Round(perYear, 2))
        {
            TransactionIds = [.. charges.Select(t => t.Id)],
        };
    }

    private sealed record Rhythm(Cadence Cadence, double Days, int Shortest, int Longest, int MinTimes)
    {
        public bool Fits(int gap) => gap >= Shortest && gap <= Longest;
    }
}

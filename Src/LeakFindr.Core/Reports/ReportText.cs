using System.Globalization;

namespace LeakFindr.Core.Reports;

/// <summary>How parts of a report are put into words, the same in both front ends.</summary>
public static class ReportText
{
    public static string Often(Cadence cadence) => cadence switch
    {
        Cadence.EveryTwoWeeks => "Every 2 weeks",
        Cadence.TwiceAYear => "Twice a year",
        _ => cadence.ToString(),
    };

    public static string Amount(RecurringCharge charge) => (charge.Varies ? "~" : "") + Money.Format(charge.Amount);

    public static string Notes(RecurringCharge charge)
    {
        var notes = new List<string>();
        if (charge.PreviousAmount is { } previous)
            notes.Add($"was {Money.Format(previous)}");
        if (charge.Varies)
            notes.Add("amount varies");
        if (!charge.Certain)
            notes.Add("seen only twice");
        return string.Join(", ", notes);
    }

    public static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Month(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>What the report leaves out, one sentence each. Empty when it leaves out nothing.</summary>
    public static IReadOnlyList<string> LeftOut(Report report)
    {
        var lines = new List<string>();
        if (report.NotCountedTimes > 0)
            lines.Add($"Not counted as spending: {Money.Format(report.NotCounted)} in {report.NotCountedTimes} transfers and card payments.");
        if (report.OtherCurrencies > 0)
            lines.Add($"Left out: {report.OtherCurrencies} transactions that are not in US dollars.");
        return lines;
    }
}

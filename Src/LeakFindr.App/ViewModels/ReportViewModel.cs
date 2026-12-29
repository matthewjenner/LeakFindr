using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LeakFindr.Core.Reports;
using LeakFindr.Core.Services;

namespace LeakFindr.App.ViewModels;

internal sealed record Period(string Name, int Days);

internal sealed record RecurringRow(string Merchant, string Often, string Amount, string PerYear, string Next, string Last, string Notes)
{
    public static RecurringRow From(RecurringCharge charge) => new(
        charge.Merchant,
        ReportText.Often(charge.Cadence),
        ReportText.Amount(charge),
        Money.Format(charge.PerYear),
        ReportText.Day(charge.NextExpected),
        ReportText.Day(charge.Last),
        ReportText.Notes(charge));
}

internal sealed record MerchantRow(string Merchant, string Times, string Total);

/// <param name="Cells">One for each month, then the total.</param>
internal sealed record CategoryRow(string Category, IReadOnlyList<string> Cells);

internal sealed record PurchaseRow(string Date, string Merchant, string Category, string Account, string Amount);

/// <summary>Where the money goes, recurring charges first. Core does the counting; this only lays it out.</summary>
internal sealed partial class ReportViewModel(AppServices services, Desk desk) : ObservableObject
{
    public IReadOnlyList<Period> Periods { get; } =
    [
        new("Last 30 days", 30),
        new("Last 120 days", ReportService.DefaultDays),
        new("Last year", 365),
        new("Last 2 years", ReportService.MaxDays),
    ];

    [ObservableProperty]
    public partial Period? Chosen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasData { get; private set; }

    public bool IsEmpty => !HasData;

    [ObservableProperty]
    public partial string PerMonth { get; private set; } = "";

    [ObservableProperty]
    public partial string PerYear { get; private set; } = "";

    [ObservableProperty]
    public partial string Range { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<RecurringRow> Recurring { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<RecurringRow> Stopped { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<MerchantRow> Merchants { get; private set; } = [];

    [ObservableProperty]
    public partial CategoryRow? CategoryHeader { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<CategoryRow> Categories { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PurchaseRow> OneOffs { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> LeftOut { get; private set; } = [];

    public void Load()
    {
        // Setting it loads, too.
        if (Chosen is null)
            Chosen = Periods.Single(p => p.Days == ReportService.DefaultDays);
        else
            Show(services.Reports.Create(Chosen.Days));
    }

    partial void OnChosenChanged(Period? value)
    {
        if (value is null)
            return;
        try
        {
            Show(services.Reports.Create(value.Days));
        }
        catch (Exception error)
        {
            desk.ShowProblem(error);
        }
    }

    private void Show(Report report)
    {
        PerMonth = Money.Format(report.RecurringPerMonth);
        PerYear = Money.Format(report.RecurringPerYear);
        Range = $"{ReportText.Day(report.From)} to {ReportText.Day(report.To)}";
        Recurring = [.. report.Recurring.Select(RecurringRow.From)];
        Stopped = [.. report.Stopped.Select(RecurringRow.From)];
        Merchants = [.. report.TopMerchants.Select(m => new MerchantRow(
            m.Merchant, m.Times == 1 ? "once" : m.Times.ToString(CultureInfo.InvariantCulture) + " times", Money.Format(m.Total)))];
        CategoryHeader = new CategoryRow("Category", [.. report.Months.Select(ReportText.Month), "Total"]);
        Categories =
        [
            .. report.Categories.Select(c => new CategoryRow(c.Category, [.. c.PerMonth.Append(c.Total).Select(Money.Whole)])),
            new CategoryRow("All", [.. report.MonthTotals.Append(report.Total).Select(Money.Whole)]),
        ];
        OneOffs = [.. report.BiggestOneOffs.Select(p =>
            new PurchaseRow(ReportText.Day(p.Date), p.Merchant, p.Category, p.Account, Money.Format(p.Amount)))];
        LeftOut = ReportText.LeftOut(report);
        HasData = report.Categories.Count + report.Recurring.Count + report.Stopped.Count + LeftOut.Count > 0;
    }
}

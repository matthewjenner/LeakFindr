using System.ComponentModel;
using System.Globalization;
using LeakFindr.Core.Reports;
using LeakFindr.Core.Services;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli.Commands;

internal class PeriodSettings : LiveSettings
{
    [CommandOption("--days <NUMBER>")]
    [Description("How many days back to look (120 unless given, at most 730).")]
    [DefaultValue(ReportService.DefaultDays)]
    public int Days { get; init; } = ReportService.DefaultDays;
}

internal sealed class ReportCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<PeriodSettings>(console, open)
{
    protected override Task<int> RunAsync(AppServices services, PeriodSettings settings, CancellationToken stop)
    {
        Report report = services.Reports.Create(settings.Days);
        ShowRecurring(report);
        if (report.Stopped.Count > 0)
            ShowStopped(report);

        string period = $"{Day(report.From)} to {Day(report.To)}";
        Table merchants = Titled($"Top merchants, {period}", "Merchant", "Times").AddColumn(Right("Total"));
        foreach (MerchantTotal merchant in report.TopMerchants)
            merchants.AddRow(new Text(merchant.Merchant), new Text(Number(merchant.Times)), new Text(Money.Format(merchant.Total)));
        Output.Write(merchants);

        ShowCategories(report);

        Table oneOffs = Titled($"Biggest one-off purchases, {period}", "Date", "Merchant", "Category", "Account").AddColumn(Right("Amount"));
        foreach (Purchase purchase in report.BiggestOneOffs)
            oneOffs.AddRow(
                new Text(Day(purchase.Date)), new Text(purchase.Merchant), new Text(purchase.Category), new Text(purchase.Account), new Text(Money.Format(purchase.Amount)));
        Output.Write(oneOffs);

        if (report.NotCountedTimes > 0)
            Output.WriteLine($"Not counted as spending: {Money.Format(report.NotCounted)} in {report.NotCountedTimes} transfers and card payments.");
        if (report.OtherCurrencies > 0)
            Output.WriteLine($"Left out: {report.OtherCurrencies} transactions that are not in US dollars.");
        return Task.FromResult(0);
    }

    private void ShowRecurring(Report report)
    {
        Table table = Titled("Recurring charges", "Merchant", "How often").AddColumns(Right("Amount"), Right("Per year"), Right("Next"));
        table.AddColumn("Notes");
        foreach (RecurringCharge charge in report.Recurring)
            table.AddRow(
                new Text(charge.Merchant),
                new Text(Name(charge.Cadence)),
                new Text((charge.Varies ? "~" : "") + Money.Format(charge.Amount)),
                new Text(Money.Format(charge.PerYear)),
                new Text(Day(charge.NextExpected)),
                new Text(Notes(charge)));
        Output.Write(table);
        Output.WriteLine($"All recurring charges: {Money.Format(report.RecurringPerMonth)} per month, {Money.Format(report.RecurringPerYear)} per year.");
        Output.WriteLine();
    }

    private void ShowStopped(Report report)
    {
        Table table = Titled("Recurring charges that seem to have stopped", "Merchant", "How often").AddColumn(Right("Amount"));
        table.AddColumn("Last");
        foreach (RecurringCharge charge in report.Stopped)
            table.AddRow(new Text(charge.Merchant), new Text(Name(charge.Cadence)), new Text(Money.Format(charge.Amount)), new Text(Day(charge.Last)));
        Output.Write(table);
    }

    private void ShowCategories(Report report)
    {
        Table table = Titled("By category and month (the last month is still running)", "Category");
        foreach (DateOnly month in report.Months)
            table.AddColumn(Right(month.ToString("yyyy-MM", CultureInfo.InvariantCulture)));
        table.AddColumn(Right("Total"));
        foreach (CategoryTotals category in report.Categories)
            table.AddRow([new Text(category.Category), .. category.PerMonth.Append(category.Total).Select(a => new Text(Money.Whole(a)))]);
        table.AddRow([new Text("All"), .. report.MonthTotals.Append(report.Total).Select(a => new Text(Money.Whole(a)))]);
        Output.Write(table);
    }

    private static string Notes(RecurringCharge charge)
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

    private static string Name(Cadence cadence) => cadence switch
    {
        Cadence.EveryTwoWeeks => "Every 2 weeks",
        Cadence.TwiceAYear => "Twice a year",
        _ => cadence.ToString(),
    };

    private static Table Titled(string title, params string[] columns) =>
        new Table { Title = new TableTitle(Markup.Escape(title)) }.AddColumns(columns);

    private static TableColumn Right(string name) => new TableColumn(name).RightAligned().NoWrap();

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}

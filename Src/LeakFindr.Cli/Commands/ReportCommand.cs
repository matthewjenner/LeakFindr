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

        string period = $"{ReportText.Day(report.From)} to {ReportText.Day(report.To)}";
        Table merchants = Titled($"Top merchants, {period}", "Merchant", "Times").AddColumn(Right("Total"));
        foreach (MerchantTotal merchant in report.TopMerchants)
            merchants.AddRow(new Text(merchant.Merchant), new Text(Number(merchant.Times)), new Text(Money.Format(merchant.Total)));
        Output.Write(merchants);

        ShowCategories(report);

        Table oneOffs = Titled($"Biggest one-off purchases, {period}", "Date", "Merchant", "Category", "Account").AddColumn(Right("Amount"));
        foreach (Purchase purchase in report.BiggestOneOffs)
            oneOffs.AddRow(
                new Text(ReportText.Day(purchase.Date)), new Text(purchase.Merchant), new Text(purchase.Category), new Text(purchase.Account), new Text(Money.Format(purchase.Amount)));
        Output.Write(oneOffs);

        foreach (string line in ReportText.LeftOut(report))
            Output.WriteLine(line);
        return Task.FromResult(0);
    }

    private void ShowRecurring(Report report)
    {
        Table table = Titled("Recurring charges", "Merchant", "How often").AddColumns(Right("Amount"), Right("Per year"), Right("Next"));
        table.AddColumn("Notes");
        foreach (RecurringCharge charge in report.Recurring)
            table.AddRow(
                new Text(charge.Merchant),
                new Text(ReportText.Often(charge.Cadence)),
                new Text(ReportText.Amount(charge)),
                new Text(Money.Format(charge.PerYear)),
                new Text(ReportText.Day(charge.NextExpected)),
                new Text(ReportText.Notes(charge)));
        Output.Write(table);
        Output.WriteLine($"All recurring charges: {Money.Format(report.RecurringPerMonth)} per month, {Money.Format(report.RecurringPerYear)} per year.");
        Output.WriteLine();
    }

    private void ShowStopped(Report report)
    {
        Table table = Titled("Recurring charges that seem to have stopped", "Merchant", "How often").AddColumn(Right("Amount"));
        table.AddColumn("Last");
        foreach (RecurringCharge charge in report.Stopped)
            table.AddRow(new Text(charge.Merchant), new Text(ReportText.Often(charge.Cadence)), new Text(Money.Format(charge.Amount)), new Text(ReportText.Day(charge.Last)));
        Output.Write(table);
    }

    private void ShowCategories(Report report)
    {
        Table table = Titled("By category and month (the last month is still running)", "Category");
        foreach (DateOnly month in report.Months)
            table.AddColumn(Right(ReportText.Month(month)));
        table.AddColumn(Right("Total"));
        foreach (CategoryTotals category in report.Categories)
            table.AddRow([new Text(category.Category), .. category.PerMonth.Append(category.Total).Select(a => new Text(Money.Whole(a)))]);
        table.AddRow([new Text("All"), .. report.MonthTotals.Append(report.Total).Select(a => new Text(Money.Whole(a)))]);
        Output.Write(table);
    }

    private static Table Titled(string title, params string[] columns) =>
        new Table { Title = new TableTitle(Markup.Escape(title)) }.AddColumns(columns);

    private static TableColumn Right(string name) => new TableColumn(name).RightAligned().NoWrap();

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}

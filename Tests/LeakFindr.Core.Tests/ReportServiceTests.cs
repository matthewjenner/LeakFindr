using LeakFindr.Core.Data;
using LeakFindr.Core.Reports;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

public sealed class ReportServiceTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private int _id;

    [Fact]
    public void CardPaymentsTransfersAndIncomeAreNotSpending()
    {
        Report report = Create(
            Charge("Synthetic Shop", 100m, 5, "GENERAL_MERCHANDISE"),
            Charge("Card payment", 900m, 5, "LOAN_PAYMENTS", "LOAN_PAYMENTS_CREDIT_CARD_PAYMENT"),
            Charge("To savings", 500m, 5, "TRANSFER_OUT"),
            Charge("From checking", -500m, 5, "TRANSFER_IN"),
            Charge("Salary", -4000m, 5, "INCOME"));
        report.MonthTotals.Sum().Should().Be(100m);
        report.TopMerchants.Should().ContainSingle().Which.Total.Should().Be(100m);
        (report.NotCounted, report.NotCountedTimes).Should().Be((1400m, 2));
    }

    [Fact]
    public void ALoanPaymentIsSpendingUnlessItIsOnACreditCard()
    {
        Transaction payment = Charge("Synthetic Loan", 2000m, 5, "LOAN_PAYMENTS", "LOAN_PAYMENTS_OTHER_PAYMENT");
        Create(payment with { AccountId = "checking" }).Total.Should().Be(2000m);
        // On a card, it is the card being paid.
        Create(payment).Total.Should().Be(0m);
    }

    [Fact]
    public void RefundsLowerTheTotals()
    {
        Report report = Create(Charge("Synthetic Shop", 100m, 9, "GENERAL_MERCHANDISE"), Charge("Synthetic Shop", -30m, 3, "GENERAL_MERCHANDISE"));
        report.TopMerchants.Single().Should().Be(new MerchantTotal("Synthetic Shop", 1, 70m));
        report.Categories.Single().Total.Should().Be(70m);
    }

    [Fact]
    public void CategoriesAreSplitByWholeMonths()
    {
        // 30 days back is November 15; November 2 is before that, but belongs to the first month shown.
        Report report = Create(30, Charge("A", 10m, 2, "FOOD_AND_DRINK"), Charge("B", 20m, 42, "FOOD_AND_DRINK"), Charge("C", 5m, 80, "TRAVEL"));
        report.Months.Should().Equal(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1));
        CategoryTotals food = report.Categories.Should().ContainSingle().Which;
        food.Category.Should().Be("Food and drink");
        food.PerMonth.Should().Equal(20m, 10m);
        report.TopMerchants.Select(m => m.Merchant).Should().Equal("A");
    }

    [Fact]
    public void OneOffsLeaveOutRecurringCharges()
    {
        Transaction[] rent = [.. Enumerable.Range(0, 6).Select(i => Charge("Synthetic Rent", 1500m, 5 + i * 30, "RENT_AND_UTILITIES"))];
        Report report = Create([.. rent, Charge("Synthetic Sofa", 800m, 20, "GENERAL_MERCHANDISE")]);
        report.BiggestOneOffs.Should().ContainSingle().Which.Merchant.Should().Be("Synthetic Sofa");
        report.Recurring.Should().ContainSingle();
        report.RecurringPerYear.Should().BeApproximately(18000m, 1m);
    }

    [Fact]
    public void OtherCurrenciesAreCountedNotAdded()
    {
        Report report = Create(Charge("Synthetic Shop", 100m, 5, "TRAVEL") with { Currency = "EUR" });
        report.MonthTotals.Sum().Should().Be(0m);
        report.OtherCurrencies.Should().Be(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(731)]
    public void ThePeriodHasLimits(int days) => FluentActions.Invoking(() => Create(days)).Should().Throw<LeakFindrException>();

    [Fact]
    public void NothingOnFileIsAnEmptyReport() => Create().Recurring.Should().BeEmpty();

    [Fact]
    public void NothingShownHoldsACanary()
    {
        Transaction[] charges = [.. Canary.Leaks.SelectMany(leak => Enumerable.Range(0, 4)
            .Select(i => Charge(leak, 10m, 5 + i * 30, leak) with { Description = leak }))];
        Report report = Create([.. charges, .. Canary.Leaks.Select(leak => Charge("One-off " + leak, 99m, 7, leak))]);
        Canary.AssertAbsent(string.Join(
            "\n", [.. report.Recurring, .. report.TopMerchants, .. report.Categories, .. report.BiggestOneOffs, .. report.Stopped]));
    }

    [Theory]
    [InlineData(1234.5, "$1,234.50")]
    [InlineData(-3, "-$3.00")]
    [InlineData(0, "$0.00")]
    public void MoneyIsWrittenTheUsWay(decimal amount, string expected) => Money.Format(amount).Should().Be(expected);

    private static Report Create(params Transaction[] transactions) => Create(120, transactions);

    private static Report Create(int days, params Transaction[] transactions)
    {
        var world = new FakeWorld();
        world.Data.Stored = AppData.Empty
            .WithAccounts("item1", [new ProviderAccount("a1", "Card " + Canary.Card, "credit card", "1234")])
            .WithChanges(transactions, []);
        return world.Services.Reports.Create(days);
    }

    private Transaction Charge(string merchant, decimal amount, int daysAgo, string category, string? detailed = null) =>
        new("t" + ++_id, "a1", Today.AddDays(-daysAgo), amount, "USD", merchant, merchant, null, category, false, detailed);
}

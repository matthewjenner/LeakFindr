using LeakFindr.Core.Data;
using LeakFindr.Core.Reports;

namespace LeakFindr.Core.Tests;

public sealed class RecurringDetectorTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static int _id;

    [Fact]
    public void AMonthlySubscriptionIsFound()
    {
        RecurringCharge found = Find(Monthly("Synthetic Stream", 15.49m, 6)).Should().ContainSingle().Which;
        found.Merchant.Should().Be("Synthetic Stream");
        found.Cadence.Should().Be(Cadence.Monthly);
        (found.Amount, found.PerMonth, found.PerYear).Should().Be((15.49m, 15.49m, 185.88m));
        (found.Times, found.Active, found.Certain, found.Varies).Should().Be((6, true, true, false));
        found.PreviousAmount.Should().BeNull();
    }

    [Theory]
    [InlineData(7, 8, Cadence.Weekly)]
    [InlineData(14, 6, Cadence.EveryTwoWeeks)]
    [InlineData(91, 5, Cadence.Quarterly)]
    [InlineData(183, 4, Cadence.TwiceAYear)]
    [InlineData(365, 2, Cadence.Yearly)]
    public void OtherRhythmsAreFound(int days, int times, Cadence expected)
    {
        RecurringCharge found = Find(Every(days, times, "Synthetic Club", 50m)).Should().ContainSingle().Which;
        found.Cadence.Should().Be(expected);
        found.Certain.Should().Be(times > 2);
    }

    [Fact]
    public void AYearlyChargeIsSpreadOverTheMonths() =>
        Find(Every(365, 2, "Synthetic Club", 120m)).Single().PerMonth.Should().BeApproximately(10m, 0.05m);

    [Fact]
    public void APriceRiseIsOneSubscriptionAndIsShown()
    {
        Transaction[] charges = Monthly("Synthetic Stream", 15.49m, 6);
        charges[^1] = charges[^1] with { Amount = 17.99m };
        RecurringCharge found = Find(charges).Should().ContainSingle().Which;
        (found.Amount, found.PreviousAmount).Should().Be((17.99m, 15.49m));
    }

    [Fact]
    public void TwoSubscriptionsAtOneMerchantAreTwo() =>
        Find([.. Monthly("Synthetic Store", 2.99m, 6), .. Monthly("Synthetic Store", 10.99m, 6, shift: 9)])
            .Select(r => r.Amount).Should().BeEquivalentTo([2.99m, 10.99m]);

    [Fact]
    public void TwoSubscriptionsOfNearlyTheSamePriceAreTwo() =>
        Find([.. Monthly("Synthetic Store", 9.99m, 6), .. Monthly("Synthetic Store", 10.99m, 6, shift: 9)])
            .Select(r => r.Amount).Should().BeEquivalentTo([9.99m, 10.99m]);

    [Fact]
    public void TheSameSubscriptionOnTwoCardsIsTwo()
    {
        Transaction[] other = [.. Monthly("Synthetic Stream", 15.49m, 6).Select(t => t with { AccountId = "other" })];
        Find([.. Monthly("Synthetic Stream", 15.49m, 6), .. other]).Should().HaveCount(2);
    }

    [Fact]
    public void ASubscriptionThatMovedToAnotherCardIsOne()
    {
        Transaction[] charges = [.. Monthly("Synthetic Stream", 15.49m, 6).Select((t, i) => i < 3 ? t : t with { AccountId = "other" })];
        Find(charges).Should().ContainSingle().Which.Times.Should().Be(6);
    }

    [Fact]
    public void APowerBillIsFoundAndMarkedAsVarying()
    {
        decimal[] amounts = [80m, 95m, 140m, 190m, 120m, 85m];
        Transaction[] bills = [.. Monthly("Synthetic Power", 1m, 6).Select((t, i) => t with { Amount = amounts[i] })];
        RecurringCharge found = Find(bills).Should().ContainSingle().Which;
        found.Varies.Should().BeTrue();
        found.Amount.Should().Be(118.33m);
    }

    [Fact]
    public void StatementNumbersDoNotHideAMerchant()
    {
        Transaction[] charges = [.. Monthly("x", 30m, 5).Select((t, i) => t with { Merchant = null, Description = $"SYNTHETIC GYM #{1000 + i} REF{i}77" })];
        Find(charges).Should().ContainSingle().Which.Merchant.Should().Be("SYNTHETIC GYM");
    }

    [Fact]
    public void AnEndedSubscriptionIsNotActive()
    {
        Transaction[] charges = [.. Monthly("Synthetic Stream", 15.49m, 6).Select(t => t with { Date = t.Date.AddDays(-90) })];
        Find(charges).Should().ContainSingle().Which.Active.Should().BeFalse();
    }

    [Fact]
    public void ANewSubscriptionSeenTwiceIsUncertain()
    {
        Find(Monthly("Synthetic Stream", 15.49m, 2)).Should().ContainSingle().Which.Certain.Should().BeFalse();
        Transaction[] differing = Monthly("Synthetic Shop", 15.49m, 2);
        differing[1] = differing[1] with { Amount = 16.10m };
        Find(differing).Should().BeEmpty();
    }

    [Fact]
    public void AnIrregularHabitIsNotRecurring()
    {
        int[] daysAgo = [3, 5, 12, 13, 29, 31, 50, 54, 77, 80];
        Find([.. daysAgo.Select((d, i) => Charge("Synthetic Coffee", 4m + i * 0.1m, Today.AddDays(-d)))]).Should().BeEmpty();
    }

    [Fact]
    public void TwoSimilarPurchasesAYearApartAtABusyShopMeanNothing()
    {
        int[] daysAgo = [400, 390, 200, 35, 20];
        decimal[] amounts = [50m, 200m, 900m, 50m, 4000m];
        Find([.. daysAgo.Select((d, i) => Charge("Synthetic Shop", amounts[i], Today.AddDays(-d)))]).Should().BeEmpty();
    }

    [Fact]
    public void PendingChargesAndRefundsAreIgnored()
    {
        Find([.. Monthly("Synthetic Stream", 15.49m, 6).Select(t => t with { Pending = true })]).Should().BeEmpty();
        Find([.. Monthly("Synthetic Stream", -15.49m, 6)]).Should().BeEmpty();
    }

    private static IReadOnlyList<RecurringCharge> Find(Transaction[] charges) => RecurringDetector.Find(charges, Today);

    private static Transaction[] Monthly(string merchant, decimal amount, int times, int shift = 0) =>
        [.. Enumerable.Range(0, times).Reverse().Select(i => Charge(merchant, amount, Today.AddDays(-4 - shift).AddMonths(-i)))];

    private static Transaction[] Every(int days, int times, string merchant, decimal amount) =>
        [.. Enumerable.Range(0, times).Reverse().Select(i => Charge(merchant, amount, Today.AddDays(-3 - i * days)))];

    private static Transaction Charge(string merchant, decimal amount, DateOnly date) =>
        new("t" + ++_id, "a1", date, amount, "USD", merchant.ToUpperInvariant(), merchant, null, "ENTERTAINMENT", false);
}

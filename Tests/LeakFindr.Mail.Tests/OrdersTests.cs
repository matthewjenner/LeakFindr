namespace LeakFindr.Mail.Tests;

public sealed class OrdersTests
{
    [Theory]
    [InlineData("Suggested", "b c a d")]
    [InlineData("Cost per year, highest first", "a c b d")]
    [InlineData("Price, highest first", "b c a d")]
    [InlineData("Price, lowest first", "a c b d")]
    [InlineData("Next charge, soonest first", "c a b d")]
    [InlineData("Last mail, newest first", "a b c d")]
    [InlineData("Last mail, oldest first", "c b a d")]
    [InlineData("Name", "a b c d")]
    public void SubscriptionsAreSortedAndWhatIsNotKnownComesLast(string order, string expected)
    {
        SubscriptionFound[] found =
        [
            Subscription("b", 100, Rhythm.Yearly, next: null, last: 20),
            Subscription("c", 30, Rhythm.Quarterly, next: 1, last: 10),
            Subscription("a", 20, Rhythm.Monthly, next: 5, last: 25),
            Subscription("d", null, Rhythm.Unknown, next: null, last: null),
        ];
        string.Join(' ', Orders.Subscriptions.Single(o => o.Name == order).Sort(found).Select(s => s.Name)).Should().Be(expected);
    }

    [Theory]
    [InlineData("Most a month", "b c a d")]
    [InlineData("Most messages in all", "a b c d")]
    [InlineData("Can unsubscribe first", "c b a d")]
    [InlineData("Last mail, newest first", "a c b d")]
    [InlineData("Last mail, oldest first", "b c a d")]
    [InlineData("Name", "a b c d")]
    public void JunkIsSorted(string order, string expected)
    {
        JunkFound[] found =
        [
            new("b", "b.invalid", 50, 9, Day(1), CanUnsubscribe: false, HasAccount: false, Doubt.None),
            new("c", "c.invalid", 40, 8, Day(2), CanUnsubscribe: true, HasAccount: false, Doubt.None),
            // Nobody should unsubscribe from a forged sender.
            new("a", "a.invalid", 60, 7, Day(3), CanUnsubscribe: true, HasAccount: false, Doubt.FailedCheck),
            new("d", "d.invalid", 1, 1, null, CanUnsubscribe: false, HasAccount: false, Doubt.None),
        ];
        string.Join(' ', Orders.Junk.Single(o => o.Name == order).Sort(found).Select(j => j.Name)).Should().Be(expected);
    }

    [Fact]
    public void APeriodStartsOnTheSameDayAndHidesNothingWithoutADate()
    {
        var today = new DateOnly(2026, 12, 30);
        Period.All[Period.Usual].Name.Should().Be("Last 3 years");
        Period.All[Period.Usual].Has(new DateOnly(2023, 12, 30), today).Should().BeTrue();
        Period.All[Period.Usual].Has(new DateOnly(2023, 12, 29), today).Should().BeFalse();
        Period.All.Should().OnlyContain(p => p.Has(null, today));
        Period.All.Single(p => p.Name == "Any time").Has(new DateOnly(1999, 1, 1), today).Should().BeTrue();
    }

    [Fact]
    public void TheCostOfAYearIsShownWhenItIsNotThePriceItself()
    {
        FindingText.Describe(Subscription("a", 15.49m, Rhythm.Monthly, 5, 25)).Should().StartWith("$15.49 monthly ($185.88 a year), next");
        FindingText.Describe(Subscription("a", 99, Rhythm.Yearly, 5, 25)).Should().StartWith("$99.00 yearly, next");
        FindingText.Describe(Subscription("a", 99, Rhythm.Unknown, 5, 25)).Should().StartWith("$99.00, next");
    }

    private static DateOnly? Day(int? day) => day is { } d ? new DateOnly(2026, 12, d) : null;

    private static SubscriptionFound Subscription(string name, decimal? price, Rhythm rhythm, int? next, int? last) => new(
        name, name + ".invalid", SubscriptionReason.SaysItRenews, price is { } p ? new Price("$", p) : null, rhythm, Day(next)?.AddMonths(1), false, Day(last),
        false, Doubt.None);
}

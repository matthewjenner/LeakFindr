using System.Diagnostics;

namespace LeakFindr.Mail.Tests;

public sealed class FindingsTests
{
    private const string Old = "old.me@example.org";
    private const string New = "me@example.net";
    private static readonly DateOnly Today = new(2026, 12, 29);

    // Subscriptions

    [Fact]
    public void ARenewalNoticeIsASubscription()
    {
        SubscriptionFound found = Subscriptions(Mail("Your membership renews soon",
            "Hi! Your annual membership will automatically renew on January 14 for $139.00. You saved $20.00 this year.", "2026-12-20")).Single();
        found.Should().Be(new SubscriptionFound("Acme", "acme.invalid", SubscriptionReason.SaysItRenews, new Price("$", 139m), Rhythm.Yearly,
            new DateOnly(2027, 1, 14), NextIsGuess: false, new DateOnly(2026, 12, 20), Canceled: false, Doubt.None));
    }

    [Theory]
    [InlineData("Your free trial ends in 3 days", "After that you pay $9.99 per month.", SubscriptionReason.TrialEnds)]
    [InlineData("A note about your plan", "Next billing date: 2027-01-05. Total: $9.99 / month", SubscriptionReason.SaysItRenews)]
    [InlineData("Your receipt from Acme", "Monthly subscription. Subtotal $9.00 Tax $0.99 Total $9.99", SubscriptionReason.SaysItRenews)]
    public void OtherWordingIsUnderstood(string subject, string text, SubscriptionReason reason)
    {
        SubscriptionFound found = Subscriptions(Mail(subject, text, "2026-12-20")).Single();
        (found.Reason, found.Price, found.Rhythm).Should().Be((reason, new Price("$", 9.99m), Rhythm.Monthly));
    }

    [Theory]
    [InlineData("Get 50% off Acme Plus", "Only $4.99 a month. Subscription automatically renews until canceled. Unsubscribe")]
    [InlineData("Acme weekly deals", "Manage your subscription preferences. Unsubscribe")]
    [InlineData("Your order has shipped", "Total: $30.00")]
    [InlineData("Re: your subscription renewal", "I think the subscription renews in May.")]
    public void AdvertisingShoppingAndTalkAreNot(string subject, string text) =>
        Subscriptions(Mail(subject, text, "2026-12-20")).Should().BeEmpty();

    [Fact]
    public void SteadyReceiptsAreASubscriptionAndTellTheNext()
    {
        SubscriptionFound found = Subscriptions(
            Mail("Your receipt", "Total $12.00", "2026-10-15"),
            Mail("Your receipt", "Total $12.00", "2026-11-15"),
            Mail("Your receipt", "Total $12.50", "2026-12-15")).Single();
        (found.Reason, found.Rhythm, found.Price, found.Next, found.NextIsGuess)
            .Should().Be((SubscriptionReason.SteadyReceipts, Rhythm.Monthly, new Price("$", 12.5m), new DateOnly(2027, 1, 15), true));
    }

    [Fact]
    public void ReceiptsWithoutARhythmOrWithOtherAmountsAreShopping()
    {
        Subscriptions(Mail("Your receipt", "Total $12.00", "2026-10-15"), Mail("Your receipt", "Total $12.00", "2026-10-29"),
            Mail("Your receipt", "Total $12.00", "2026-12-15")).Should().BeEmpty();
        Subscriptions(Mail("Your receipt", "Total $12.00", "2026-10-15"), Mail("Your receipt", "Total $80.00", "2026-11-15"),
            Mail("Your receipt", "Total $31.00", "2026-12-15")).Should().BeEmpty();
    }

    [Fact]
    public void ACanceledOneIsMarkedUntilItChargesAgain()
    {
        MailMessage renewal = Mail("Your plan renews soon", "$5.00", "2026-10-01");
        MailMessage canceled = Mail("Your subscription has been canceled", "Sorry to see you go.", "2026-10-05");
        Subscriptions(renewal, canceled).Single().Canceled.Should().BeTrue();
        Subscriptions(renewal, canceled, Mail("Your receipt", "$5.00", "2026-11-01")).Single().Canceled.Should().BeFalse();
        Subscriptions(renewal, Mail("Terms", "If your subscription is canceled, you keep access.", "2026-10-05")).Single().Canceled.Should().BeFalse();
    }

    [Fact]
    public void AFakeNoticeIsSuspiciousAndNotMixedWithTheRealOne()
    {
        MailMessage real = Mail("Your plan renews soon", "$5.00", "2026-12-01");
        MailMessage fake = Mail("Your plan renews today", "$499.00", "2026-12-20") with { SenderCheck = SenderCheck.Failed };
        IReadOnlyList<SubscriptionFound> found = Subscriptions(real, fake);
        found.Select(f => (f.Doubt, f.Price!.Amount)).Should().Equal((Doubt.None, 5m), (Doubt.FailedCheck, 499m));
        FindingText.Why(found[1]).Should().StartWith("SUSPICIOUS");
    }

    [Fact]
    public void ACompanyThatBillsFromAPersonalAddressIsSuspicious() =>
        Subscriptions(Mail("Your antivirus subscription has been renewed", "Total $399.99", "2026-12-20", from: "billing4411@gmail.invalid"))
            .Single().Doubt.Should().Be(Doubt.PersonalAddress);

    [Fact]
    public void TheCostliestComesFirstAfterTrials() =>
        Subscriptions(
            Mail("Your plan renews yearly", "$60.00", "2026-12-01", "Yearly", "a@yearly.invalid"),
            Mail("Your plan renews monthly", "$15.00", "2026-12-01", "Monthly", "a@monthly.invalid"),
            Mail("Your trial ends soon", "$1.00", "2026-12-01", "Trial", "a@trial.invalid"))
            .Select(s => s.Name).Should().Equal("Trial", "Monthly", "Yearly");

    // Prices and dates

    [Theory]
    [InlineData("Total: $1,299.00", "$1299.00")]
    [InlineData("You were charged USD 12.99", "USD 12.99")]
    [InlineData("$0.00 today, then $7.99", "$7.99")]
    [InlineData("from $5.00 or $9.00", null)]
    [InlineData("no price", null)]
    public void PricesAreFound(string text, string? price) => Wording.PriceIn(text)?.ToString().Should().Be(price);

    [Theory]
    [InlineData("renews on Jan 5", "2027-01-05")]
    [InlineData("expires 5 January 2027", "2027-01-05")]
    [InlineData("ends 01/05/2027", "2027-01-05")]
    [InlineData("Payment date: Dec 1, 2026. Renews February 1st, 2027", "2027-02-01")]
    [InlineData("renews February 30", null)]
    [InlineData("renews 99/99/2027", null)]
    [InlineData("renews on Feb 29", null)]
    [InlineData("renews January 1, 2040", null)]
    public void DatesAreFound(string text, string? date) =>
        Wording.DueIn(text, new DateOnly(2026, 12, 20)).Should().Be(date is null ? null : DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

    // Junk

    [Fact]
    public void JunkIsSortedByHowMuchComes()
    {
        IReadOnlyList<JunkFound> junk = Find(null,
        [
            .. Enumerable.Range(1, 20).Select(day => Mail("Deals", "Unsubscribe", $"2026-12-{day:00}", "Loud", "x@loud.invalid")),
            Mail("Deals", "Unsubscribe", "2026-12-01", "Quiet", "x@quiet.invalid"),
            Mail("Lunch?", "At noon", "2026-12-01", "Friend", "friend@mail.invalid"),
        ]).Junk;
        junk.Select(j => (j.Name, j.Messages, Math.Round(j.PerMonth))).Should().Equal(("Loud", 20, 20), ("Quiet", 1, 1));
    }

    [Fact]
    public void TheAdviceFitsTheSender()
    {
        MailMessage junk = Mail("Deals", "Big sale", "2026-12-01") with { IsBulk = true };
        Advice(junk with { CanUnsubscribe = true }).Should().Be("Unsubscribe with the link in its text.");
        Advice(junk with { CanUnsubscribe = true, UnsubscribeBy = UnsubscribeBy.OneClick }).Should().Be("Can be unsubscribed with one click.");
        Advice(junk).Should().Contain("block it");
        Advice(junk with { CanUnsubscribe = true, SenderCheck = SenderCheck.Failed }).Should().StartWith("SUSPICIOUS").And.NotContain("nsubscribe");
        Advice(junk with { CanUnsubscribe = true }, Mail("Your order has shipped", "", "2026-12-02")).Should().Contain("have an account");

        static string Advice(params MailMessage[] messages) => FindingText.Advice(Find(null, messages).Junk.Single());
    }

    [Fact]
    public void TheWaysToUnsubscribeAreCountedBySender()
    {
        IReadOnlyList<JunkFound> junk = Find(null,
            Deal("a", UnsubscribeBy.Page, "2026-12-01"),
            Deal("a", UnsubscribeBy.OneClick, "2026-12-02"),
            Deal("a", UnsubscribeBy.None, "2026-12-03"),
            Deal("b", UnsubscribeBy.Page, "2026-12-01"),
            Deal("c", UnsubscribeBy.Mail, "2026-09-28"),
            Deal("d", UnsubscribeBy.None, "2026-12-01"),
            Deal("e", UnsubscribeBy.None, "2026-12-01") with { CanUnsubscribe = false },
            Deal("f", UnsubscribeBy.Page, "2026-12-01") with { SenderCheck = SenderCheck.Failed }).Junk;
        FindingText.Ways(junk).Split('\n').Should().Equal(
            "One click: 1 senders, 3 messages in the last 3 months",
            "Web page: 1 senders, 1 messages in the last 3 months",
            "By mail: 1 senders, 0 messages in the last 3 months",
            "Only a link in the text: 1 senders, 1 messages in the last 3 months",
            "No way: 1 senders, 1 messages in the last 3 months",
            "Suspicious: 1 senders, 1 messages in the last 3 months");
        junk.Where(j => j.CanBeChosen).Select(j => j.Name).Order().Should().Equal("a", "b", "c");

        static MailMessage Deal(string name, UnsubscribeBy by, string date) =>
            Mail("Deals", "Big sale", date, name, $"x@{name}.invalid") with { IsBulk = true, CanUnsubscribe = true, UnsubscribeBy = by };
    }

    // Accounts

    [Fact]
    public void AccountsAreFoundAndOrdered()
    {
        Findings found = Find(Old,
            Mail("Your order has shipped", "", "2026-12-20", "Shop", "x@shop.invalid", Old),
            Mail("New sign-in to your account", "", "2026-12-01", "Forum", "x@forum.invalid", Old),
            Mail("Your statement is ready", "", "2026-11-01", "Savings", "x@savings.invalid", Old),
            Mail("Your appointment", "", "2026-10-01", "Corner Dental", "x@corner.invalid", Old),
            Mail("Deals", "Unsubscribe", "2026-12-20", "Loud", "x@loud.invalid", Old),
            Mail("New sign-in", "", "2026-12-20", "Elsewhere", "x@elsewhere.invalid", New),
            Mail("Reset your password", "", "2026-12-20", "Fake", "x@fake.invalid", Old) with { SenderCheck = SenderCheck.Failed });
        found.Accounts.Select(a => (a.Name, a.Priority)).Should().Equal(
            ("Savings", Priority.First), ("Corner Dental", Priority.First), ("Forum", Priority.Soon), ("Shop", Priority.Later));
        found.Moved.Should().BeEmpty();
    }

    [Fact]
    public void AnAccountThatWritesToTheNewAddressSinceIsMoved()
    {
        MailMessage before = Mail("Your statement is ready", "", "2026-10-01", to: Old);
        MailMessage after = Mail("Your statement is ready", "", "2026-11-01", to: New);
        MailMessage deals = Mail("Deals", "Unsubscribe", "2026-11-01", to: New);
        Find(Old, before, after).Moved.Should().ContainSingle();
        Find(Old, before, deals).Accounts.Should().ContainSingle();
        Find(Old, after, before with { Date = after.Date!.Value.AddDays(5) }).Accounts.Should().ContainSingle();
    }

    [Fact]
    public void WithoutAnOldAddressThereAreNoAccounts() =>
        Find(null, Mail("Your statement is ready", "", "2026-10-01", to: Old)).Accounts.Should().BeEmpty();

    // Senders

    [Theory]
    [InlineData("a@news.acme.invalid", "Acme News", "acme.invalid")]
    [InlineData("receipts+acme@pay.invalid", "Acme Inc", "receipts+acme@pay.invalid")]
    [InlineData("gmail.fan@gmail.invalid", "Gmail Fan", "gmail.fan@gmail.invalid")]
    [InlineData("a@acme.invalid", "", "a@acme.invalid")]
    public void ACompanyIsOneSender(string address, string name, string id) =>
        Sender.Of(Mail("", "", "2026-12-01", name, address)).Id.Should().Be(id);

    [Theory]
    [InlineData("mail.acme.co.uk", "acme.co.uk")]
    [InlineData("mail.acme.invalid", "acme.invalid")]
    [InlineData("acme.invalid", "acme.invalid")]
    [InlineData("", "")]
    public void TheRegisteredPartOfADomainIsFound(string domain, string registered) => Sender.DomainOf(domain).Should().Be(registered);

    [Theory]
    [InlineData("old.me+shop@example.org", true)]
    [InlineData("OLD.ME@example.org", true)]
    [InlineData("oldme@example.org", false)]
    [InlineData("old.me@example.net", false)]
    public void AMailboxIsRecognized(string address, bool same) => Sender.SameMailbox(address, Old).Should().Be(same);

    [Fact]
    public void DotsDoNotCountWhereTheServiceIgnoresThem() =>
        Sender.SameMailbox("old.me@gmail.invalid", "oldme@gmail.invalid").Should().BeTrue();

    [Fact]
    public void NothingWrittenByAStrangerBreaksIt()
    {
        string[] parts = ["your ", "renews ", "$", "$1,", "9", "99999999999", "/", "jan ", "total ", "your trial ", "2026-", "@", "."];
        MailMessage[] messages = [.. parts.Select(p => string.Concat(Enumerable.Repeat(p, 200_000 / p.Length)))
            .Select((text, i) => Mail(text, text, "2026-12-01", text, i % 2 == 0 ? text : "@"))];
        long started = Stopwatch.GetTimestamp();
        Find("@", messages);
        Find(Old, [Mail("", "", "2026-12-01") with { SenderAddress = "", Date = null, Recipients = [] }, Mail("Your receipt", "$1.00", "2026-12-01") with { Date = null }]);
        Stopwatch.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void ThousandsOfMessagesTakeSeconds()
    {
        string text = string.Concat(Enumerable.Repeat("Your account has news for you, from $5.00 on January 5. ", 200));
        MailMessage[] messages = [.. Enumerable.Range(0, 3_000).Select(i => Mail("News", text, "2026-12-01", "Acme", $"x@acme{i % 300}.invalid"))];
        long started = Stopwatch.GetTimestamp();
        Find(Old, messages);
        TimeSpan took = Stopwatch.GetElapsedTime(started);
        TestContext.Current.TestOutputHelper?.WriteLine($"3,000 messages took {took.TotalSeconds:0.0} s");
        took.Should().BeLessThan(TimeSpan.FromSeconds(60));
    }

    private static IReadOnlyList<SubscriptionFound> Subscriptions(params MailMessage[] messages) => Find(null, messages).Subscriptions;

    private static Findings Find(string? oldAddress, params MailMessage[] messages) =>
        Findings.From(messages, oldAddress, Today, TestContext.Current.CancellationToken);

    private static MailMessage Mail(string subject, string text, string date, string name = "Acme", string from = "x@acme.invalid", string to = New) =>
        // Noon here, so that the day is the same wherever the tests run.
        new(name, from, [to], new DateTimeOffset(DateTime.Parse(date + " 12:00", System.Globalization.CultureInfo.InvariantCulture)),
            subject, text, HasHeaders: true, CanUnsubscribe: false, IsBulk: false, SenderCheck.Passed);
}

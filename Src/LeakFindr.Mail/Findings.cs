using System.Text.RegularExpressions;

namespace LeakFindr.Mail;

/// <summary>Why something is taken for a subscription.</summary>
public enum SubscriptionReason
{
    SaysItRenews,
    TrialEnds,
    SteadyReceipts,
}

/// <param name="From">The sender's domain or address. The name can be made up.</param>
/// <param name="Next">The next charge, when a message says so or the rhythm tells.</param>
/// <param name="NextIsGuess">Worked out from the rhythm, not written in a message.</param>
public sealed record SubscriptionFound(
    string Name,
    string From,
    SubscriptionReason Reason,
    Price? Price,
    Rhythm Rhythm,
    DateOnly? Next,
    bool NextIsGuess,
    DateOnly? LastMail,
    bool Canceled,
    Doubt Doubt)
{
    /// <summary>Counted as one charge a year when the rhythm is not known.</summary>
    public decimal CostPerYear => (Price?.Amount ?? 0) * Rhythm switch
    {
        Rhythm.Weekly => 52,
        Rhythm.Monthly => 12,
        Rhythm.Quarterly => 4,
        _ => 1,
    };
}

/// <param name="PerMonth">Messages a month, over at least one month.</param>
/// <param name="CanUnsubscribe">In the headers or with a link in the text.</param>
/// <param name="HasAccount">The same sender also writes about an account, orders or bills.</param>
/// <param name="UnsubscribeBy">As the newest message says that has it in its headers: older ones may not work anymore.</param>
/// <param name="Recent">Messages in the last 3 months.</param>
public sealed record JunkFound(
    string Name,
    string From,
    int Messages,
    double PerMonth,
    DateOnly? LastMail,
    bool CanUnsubscribe,
    bool HasAccount,
    Doubt Doubt,
    UnsubscribeBy UnsubscribeBy = UnsubscribeBy.None,
    int Recent = 0)
{
    /// <summary>Worth a tick: a real sender with a known way to unsubscribe. A suspicious one must never get an answer.</summary>
    public bool CanBeChosen => Doubt == Doubt.None && UnsubscribeBy != UnsubscribeBy.None;
}

/// <summary>What to move first.</summary>
public enum Priority
{
    /// <summary>Money, health, the phone, or what guards other accounts.</summary>
    First,

    /// <summary>It charges, or has a password to reset.</summary>
    Soon,

    Later,
}

public sealed record AccountFound(string Name, string From, Priority Priority, DateOnly? LastMail);

/// <param name="Accounts">Accounts that still write to the old address, most important first. Empty when none was given.</param>
/// <param name="Moved">Accounts that wrote to the old address once, and to another one since.</param>
public sealed record Findings(
    IReadOnlyList<SubscriptionFound> Subscriptions,
    IReadOnlyList<JunkFound> Junk,
    IReadOnlyList<AccountFound> Accounts,
    IReadOnlyList<AccountFound> Moved)
{
    private static readonly Regex Important = new(
        @"\b(bank|banking|credit|card|loan|mortgage|insurance|invest\w*|brokerage|retirement|payroll|tax|taxes|health|medical|pharmacy|doctor|dental|clinic|hospital|wireless|mobile|electric|energy|water|utility|utilities|government|password manager|apple|google|microsoft)\b",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    /// <param name="oldAddress">The address to move away from, or null to leave accounts out.</param>
    public static Findings From(IReadOnlyList<MailMessage> messages, string? oldAddress, DateOnly today, CancellationToken stop = default)
    {
        var read = new List<Read>(messages.Count);
        foreach (MailMessage message in messages.Where(m => m.SenderAddress.Length > 0))
        {
            stop.ThrowIfCancellationRequested();
            read.Add(new Read(message));
        }
        // Newest first within each sender.
        Read[][] senders = [.. read.GroupBy(r => r.Sender).Select(g => g.OrderByDescending(r => r.Date).ToArray())];
        (AccountFound Account, bool Moved)[] accounts = oldAddress is null ? [] : [.. senders.Select(s => AccountOf(s, oldAddress)).OfType<(AccountFound, bool)>()];
        return new Findings(
            [
                .. senders.Select(s => SubscriptionOf(s, today)).OfType<SubscriptionFound>()
                    .OrderBy(s => s.Canceled).ThenBy(s => s.Doubt != Doubt.None).ThenBy(s => s.Reason != SubscriptionReason.TrialEnds)
                    .ThenByDescending(s => s.CostPerYear).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase),
            ],
            [.. senders.Select(s => JunkOf(s, today)).OfType<JunkFound>().OrderByDescending(j => j.PerMonth).ThenBy(j => j.Name, StringComparer.OrdinalIgnoreCase)],
            InOrder(moved: false),
            InOrder(moved: true));

        AccountFound[] InOrder(bool moved) =>
            [.. accounts.Where(a => a.Moved == moved).Select(a => a.Account).OrderBy(a => a.Priority).ThenByDescending(a => a.LastMail)];
    }

    private static SubscriptionFound? SubscriptionOf(Read[] all, DateOnly today)
    {
        Read[] signs = [.. all.Where(r => r.Is(Topics.Renewal | Topics.TrialEnding))];
        (DateOnly Date, Price? Price)[] receipts =
            [.. all.Where(r => r.Is(Topics.Receipt) && r.Date is not null).DistinctBy(r => r.Date).Select(r => (r.Date!.Value, r.Price))];
        Rhythm steady = RhythmOf(receipts);
        if (signs.Length == 0 && steady == Rhythm.Unknown)
            return null;

        Read[] about = signs.Length > 0 ? signs : [.. all.Where(r => r.Is(Topics.Receipt))];
        Rhythm rhythm = steady != Rhythm.Unknown ? steady : about.Select(r => Wording.RhythmIn(r.All)).FirstOrDefault(r => r != Rhythm.Unknown);
        DateOnly? next = about.Select(r => r.Date is { } sent ? Wording.DueIn(r.All, sent) : null).FirstOrDefault(d => d >= today);
        bool guess = false;
        // One cycle ahead only: when the charge before did not come either, it may well have ended.
        if (next is null && receipts.Length > 0 && After(receipts[0].Date, rhythm) is { } expected && expected >= today)
            (next, guess) = (expected, true);
        Read? canceled = all.FirstOrDefault(r => r.Is(Topics.Canceled));
        return new SubscriptionFound(
            NameOf(all),
            all[0].Sender.Id,
            signs.Length == 0 ? SubscriptionReason.SteadyReceipts
                : signs[0].Is(Topics.TrialEnding) ? SubscriptionReason.TrialEnds : SubscriptionReason.SaysItRenews,
            about.Select(r => r.Price).FirstOrDefault(p => p is not null) ?? receipts.Select(r => r.Price).FirstOrDefault(p => p is not null),
            rhythm,
            next,
            guess,
            all[0].Date,
            canceled is not null && !all.Any(r => r.Date > canceled.Date && r.Is(Topics.Renewal | Topics.TrialEnding | Topics.Receipt)),
            DoubtOf(all[0].Sender, bills: true));
    }

    /// <summary>The rhythm of three or more similar charges, or of two equal ones. Shopping has none.</summary>
    private static Rhythm RhythmOf((DateOnly Date, Price? Price)[] receipts)
    {
        if (receipts.Length < 2 || receipts.Any(r => r.Price is null) || receipts.DistinctBy(r => r.Price!.Currency).Count() > 1)
            return Rhythm.Unknown;
        decimal lowest = receipts.Min(r => r.Price!.Amount), highest = receipts.Max(r => r.Price!.Amount);
        if (receipts.Length == 2 ? lowest != highest : highest > lowest * 1.25m)
            return Rhythm.Unknown;
        Rhythm[] gaps = [.. receipts.Zip(receipts.Skip(1), (later, earlier) => GapOf(later.Date.DayNumber - earlier.Date.DayNumber)).Distinct()];
        return gaps.Length == 1 ? gaps[0] : Rhythm.Unknown;
    }

    private static Rhythm GapOf(int days) => days switch
    {
        >= 6 and <= 8 => Rhythm.Weekly,
        >= 26 and <= 35 => Rhythm.Monthly,
        >= 85 and <= 97 => Rhythm.Quarterly,
        >= 350 and <= 380 => Rhythm.Yearly,
        _ => Rhythm.Unknown,
    };

    private static DateOnly? After(DateOnly date, Rhythm rhythm) => rhythm switch
    {
        Rhythm.Weekly => date.AddDays(7),
        Rhythm.Monthly => date.AddMonths(1),
        Rhythm.Quarterly => date.AddMonths(3),
        Rhythm.Yearly => date.AddYears(1),
        _ => null,
    };

    private static JunkFound? JunkOf(Read[] all, DateOnly today)
    {
        Read[] junk = [.. all.Where(r => r.ToList && !r.Is(Topics.Account))];
        if (junk.Length == 0)
            return null;
        // Up to today, so that a sender that has stopped by itself sinks to the end.
        int days = junk[^1].Date is { } first ? today.DayNumber - first.DayNumber : 0;
        return new JunkFound(
            NameOf(junk),
            junk[0].Sender.Id,
            junk.Length,
            junk.Length * 30.0 / Math.Max(30, days),
            junk[0].Date,
            junk.Any(r => r.OffersUnsubscribe),
            all.Any(r => r.Is(Topics.Account)),
            DoubtOf(junk[0].Sender, bills: false),
            junk.Select(r => r.Message.UnsubscribeBy).FirstOrDefault(by => by != UnsubscribeBy.None),
            junk.Count(r => r.Date >= today.AddMonths(-3)));
    }

    private static (AccountFound, bool Moved)? AccountOf(Read[] all, string oldAddress)
    {
        // A made-up sign-in alert is no account, and nobody has an account with a person.
        if (DoubtOf(all[0].Sender, bills: true) != Doubt.None)
            return null;
        Read[] about = [.. all.Where(r => r.Is(Topics.Account))];
        Read? old = about.FirstOrDefault(r => r.WentTo(oldAddress));
        if (old is null)
            return null;
        string name = NameOf(all);
        Priority priority =
            about.Any(r => r.Is(Topics.Bill)) || Important.IsMatch(name) || about.Any(r => Important.IsMatch(r.Subject)) ? Priority.First
            : about.Any(r => r.Is(Topics.SignIn | Topics.Receipt | Topics.Renewal | Topics.TrialEnding)) ? Priority.Soon
            : Priority.Later;
        bool moved = about.Any(r => r.Date > old.Date && r.Message.Recipients.Count > 0 && !r.WentTo(oldAddress));
        return (new AccountFound(name, all[0].Sender.Id, priority, old.Date), moved);
    }

    private static Doubt DoubtOf(Sender sender, bool bills) =>
        sender.FailedCheck ? Doubt.FailedCheck : bills && sender.IsPersonal ? Doubt.PersonalAddress : Doubt.None;

    /// <summary>The name used most, or where it came from when there is none.</summary>
    private static string NameOf(Read[] all) =>
        all.Select(r => r.Message.SenderName).Where(n => n.Length > 0).GroupBy(n => n).MaxBy(g => g.Count())?.Key ?? all[0].Sender.Id;

    /// <summary>A message and what its words say.</summary>
    private sealed class Read
    {
        private readonly Topics _topics;

        public Read(MailMessage message)
        {
            Message = message;
            Sender = Sender.Of(message);
            Subject = Wording.Subject(message);
            All = Wording.All(message);
            Date = message.Date is { } date ? DateOnly.FromDateTime(date.ToLocalTime().DateTime) : null;
            OffersUnsubscribe = message.CanUnsubscribe || Wording.OffersUnsubscribe(All);
            ToList = message.IsBulk || OffersUnsubscribe;
            _topics = Wording.TopicsOf(Subject, All, ToList);
            Price = Is(Topics.Receipt | Topics.Renewal | Topics.TrialEnding) ? Wording.PriceIn(All) : null;
        }

        public MailMessage Message { get; }
        public Sender Sender { get; }
        public string Subject { get; }
        public string All { get; }
        public DateOnly? Date { get; }
        public Price? Price { get; }
        public bool ToList { get; }
        public bool OffersUnsubscribe { get; }

        /// <summary>About at least one of these.</summary>
        public bool Is(Topics any) => (_topics & any) != 0;

        public bool WentTo(string address) => Message.Recipients.Any(r => Sender.SameMailbox(r, address));
    }
}

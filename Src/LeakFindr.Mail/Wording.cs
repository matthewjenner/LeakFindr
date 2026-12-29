using System.Globalization;
using System.Text.RegularExpressions;

namespace LeakFindr.Mail;

/// <summary>What a message is about, as far as its words tell.</summary>
[Flags]
internal enum Topics
{
    None = 0,
    Renewal = 1,
    TrialEnding = 2,
    Receipt = 4,
    Canceled = 8,
    SignIn = 16,
    Bill = 32,
    Order = 64,
    Welcome = 128,

    /// <summary>Only someone with an account gets these.</summary>
    Account = Renewal | TrialEnding | Receipt | Canceled | SignIn | Bill | Order | Welcome,
}

/// <summary>How often something is charged.</summary>
public enum Rhythm
{
    Unknown,
    Weekly,
    Monthly,
    Quarterly,
    Yearly,
}

/// <summary>An amount as it was written, such as $15.49.</summary>
public sealed record Price(string Currency, decimal Amount)
{
    public override string ToString() => Currency + Amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>
/// Finds topics, prices and dates in the text of a message. English only. The engine used never backtracks, so no
/// message can be written to make it run for ages.
/// </summary>
internal static class Wording
{
    /// <summary>What matters in a notice is near its beginning.</summary>
    private const int MaxText = 10_000;

    private const int MaxMatches = 20;

    private const string Plan = "(subscription|membership|plan|trial|domain|license|policy)";

    private static readonly string Symbols = "[$" + (char)0xA3 + (char)0x20AC + "]";
    private static readonly string Amount = "(?<currency>" + Symbols + @"|\b(usd|eur|gbp|cad) ?)\s?(?<amount>[0-9]{1,3}(,[0-9]{3})+(\.[0-9]{2})?|[0-9]{1,6}(\.[0-9]{2})?)\b";

    private const string Month = "(?<month>jan(uary)?|feb(ruary)?|mar(ch)?|apr(il)?|may|june?|july?|aug(ust)?|sep(t|tember)?|oct(ober)?|nov(ember)?|dec(ember)?)";
    private const string Date =
        @"\b(" + Month + @"\.? (?<day>[0-9]{1,2})(st|nd|rd|th)?(,? (?<year>20[0-9]{2}))?"
        + @"|(?<day>[0-9]{1,2})(st|nd|rd|th)? " + Month + @"\.?(,? (?<year>20[0-9]{2}))?"
        + @"|(?<year>20[0-9]{2})-(?<number>[0-9]{2})-(?<day>[0-9]{2})"
        + @"|(?<number>[0-9]{1,2})/(?<day>[0-9]{1,2})/(?<year>20[0-9]{2}))\b";

    // Anywhere: about the reader's own plan, not one on offer.
    private static readonly Regex OwnRenewal = Pattern(
        @"\byour ([\w'&+.-]+ ){0,4}" + Plan + @" (\w+ ){0,4}(auto-?)?(renew|renews|renewed|renewal|renewing)\b"
        + @"|\bwe('ll| will) (automatically )?renew your\b");
    // In a message that is not sent to a list.
    private static readonly Regex PlainRenewal = Pattern(
        @"\bnext (billing|payment|charge|renewal)( date)?\b|\brecurring (payment|charge)\b|\bauto(matically|matic)?[ -]?renew");
    private static readonly Regex SubjectRenewal = Pattern(
        @"\bauto(matic|matically)?[ -]?renew|\b(will|to|has|has been|was|is) renew(ed|ing)?\b|\brenews\b|\brenewal\b|\b(subscription|membership) (payment|confirmation|receipt|invoice)\b|\brecurring payment\b");
    private static readonly Regex Trial = Pattern(
        @"\b(your|free) (\w+ ){0,3}trial (\w+ ){0,3}(ends?|ending|expires?|expiring)\b");
    private static readonly Regex Cancellation = Pattern(
        @"(?<condition>\b(if|when|once|unless|until|after) )?\byour ([\w'&+.-]+ ){0,4}(subscription|membership|plan|trial) (has been|was|is|is now) cancel+ed\b");
    private static readonly Regex SubjectCancellation = Pattern(
        @"\bcancel+ation (confirmation|confirmed|complete)|\bconfirm\w* (\w+ ){0,3}cancel+ation\b|\b(subscription|membership|plan|trial) (\w+ ){0,3}cancel+ed\b");

    private static readonly Regex SubjectReceipt = Pattern(
        @"\breceipt\b|\binvoice\b|\bpayment (received|confirmation|confirmed|successful|processed)\b|\bthank(s| you) for your (payment|purchase)\b|\bwe received your payment\b");
    private static readonly Regex SubjectSignIn = Pattern(
        @"\bpassword\b|\b(verification|security|login|sign-?in|one-time|access) code\b|\bverify your\b|\bconfirm your (email|account|identity)\b|\bnew (device|login|log-?in|sign-?in)\b|\b(sign|log)-?in (attempt|alert|from|to)\b|\bsecurity (alert|notice|notification)\b|\b(two|2)-(step|factor)\b");
    private static readonly Regex SubjectBill = Pattern(
        @"\be?-?statement\b|\b(your|new) (\w+ ){0,3}bill\b|\bbill is (ready|due|available)\b|\bpayment (is )?(due|scheduled|reminder)\b|\bauto-?pay\b|\bamount due\b|\btax (form|document)|\bdirect deposit\b");
    private static readonly Regex SubjectOrder = Pattern(
        @"\border (confirmation|confirmed|number|received|has|is|was|#)|\byour (\w+ ){0,3}(order (of|from)|package|shipment|reservation|booking|itinerary|appointment)\b|\b(has|have) shipped\b|\bout for delivery\b");
    private static readonly Regex SubjectWelcome = Pattern(
        @"\bwelcome to\b|\bthank(s| you) for (signing up|registering|joining|creating)\b|\byour (\w+ ){0,2}account\b|\baccount (created|activated|activation)\b");

    private static readonly Regex Subscription = Pattern(@"\b(subscription|membership)\b");
    private static readonly Regex Reply = Pattern(@"^(re|fw|fwd): ");

    private static readonly Regex Amounts = Pattern(Amount);
    private static readonly Regex Charge = Pattern(
        @"\b(total|amount|charged?|billed|paid|renews?|renewal|renewed|price)\b.{0,60}?" + Amount);
    private static readonly Regex Due = Pattern(
        @"\b(renews?|renewal|next (billing|payment|charge)|(billing|payment|due|charge) date|charged|billed|ends?|ending|expires?|expiring|due)\b.{0,60}?" + Date);

    private static readonly Regex WeeklyWords = Pattern(@"\b(weekly|(per|every|each) week)\b|/ ?(wk|week)\b");
    private static readonly Regex MonthlyWords = Pattern(@"\b(monthly|(per|a|every|each) month)\b|/ ?(mo|month)\b");
    private static readonly Regex QuarterlyWords = Pattern(@"\b(quarterly|(per|every) quarter|every (3|three) months)\b");
    private static readonly Regex YearlyWords = Pattern(@"\b(yearly|annual|annually|(per|a|every|each) year)\b|/ ?(yr|year)\b");

    public static string Subject(MailMessage message) => Flat(message.Subject);

    public static string All(MailMessage message) => Flat(message.Subject + "\n" + message.Text);

    public static bool OffersUnsubscribe(string all) => all.Contains("unsubscribe", StringComparison.OrdinalIgnoreCase);

    /// <param name="toList">Sent to a list. Advertising mentions renewals too, so there the body counts for less.</param>
    public static Topics TopicsOf(string subject, string all, bool toList)
    {
        // Replies and forwards are people talking about something.
        if (Reply.IsMatch(subject))
            return Topics.None;
        var topics = Topics.None;
        Add(Topics.TrialEnding, Trial.IsMatch(subject) || !toList && Trial.IsMatch(all));
        Add(Topics.Renewal, SubjectRenewal.IsMatch(subject) || OwnRenewal.IsMatch(all) || !toList && PlainRenewal.IsMatch(all));
        Add(Topics.Canceled, SubjectCancellation.IsMatch(subject) || Cancellation.Matches(all).Take(MaxMatches).Any(m => !m.Groups["condition"].Success));
        Add(Topics.Receipt, SubjectReceipt.IsMatch(subject));
        Add(Topics.SignIn, SubjectSignIn.IsMatch(subject));
        Add(Topics.Bill, SubjectBill.IsMatch(subject));
        Add(Topics.Order, SubjectOrder.IsMatch(subject));
        Add(Topics.Welcome, !toList && SubjectWelcome.IsMatch(subject));
        // A receipt for a subscription says that it comes again.
        Add(Topics.Renewal, topics.HasFlag(Topics.Receipt) && Subscription.IsMatch(toList ? subject : all));
        return topics;

        void Add(Topics topic, bool found) => topics |= found ? topic : Topics.None;
    }

    /// <summary>The amount next to a word such as total, or the only amount there is. Null when it is not clear.</summary>
    public static Price? PriceIn(string all)
    {
        if (Prices(Charge, all).FirstOrDefault() is { } charged)
            return charged;
        Price[] different = [.. Prices(Amounts, all).Distinct().Take(2)];
        return different.Length == 1 ? different[0] : null;
    }

    /// <summary>The first date after the message's own that something renews, ends or is due on.</summary>
    public static DateOnly? DueIn(string all, DateOnly sent) => Due.Matches(all).Take(MaxMatches)
        .Select(m => DateFrom(m, sent))
        .FirstOrDefault(d => d > sent && d < sent.AddDays(400));

    /// <summary>What the words say, or unknown when they name more than one: an offer to switch to a yearly plan does.</summary>
    public static Rhythm RhythmIn(string all)
    {
        Rhythm[] found =
        [
            .. new[]
            {
                (Rhythm.Weekly, WeeklyWords), (Rhythm.Monthly, MonthlyWords), (Rhythm.Quarterly, QuarterlyWords), (Rhythm.Yearly, YearlyWords),
            }.Where(r => r.Item2.IsMatch(all)).Select(r => r.Item1),
        ];
        return found.Length == 1 ? found[0] : Rhythm.Unknown;
    }

    private static IEnumerable<Price> Prices(Regex pattern, string text) => pattern.Matches(text).Take(MaxMatches)
        .Select(m => new Price(
            m.Groups["currency"].Value.Trim().ToUpperInvariant() is { Length: > 1 } code ? code + " " : m.Groups["currency"].Value,
            decimal.Parse(m.Groups["amount"].Value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture)))
        .Where(p => p.Amount > 0);

    private static DateOnly? DateFrom(Match match, DateOnly sent)
    {
        int month = match.Groups["number"].Success
            ? Number("number")
            : "janfebmaraprmayjunjulaugsepoctnovdec".IndexOf(match.Groups["month"].Value[..3].ToLowerInvariant(), StringComparison.Ordinal) / 3 + 1;
        if (match.Groups["year"].Success)
            return Valid(Number("year"));
        // Without a year, the next time that day comes around.
        return Valid(sent.Year) is { } date && date >= sent ? date : Valid(sent.Year + 1);

        int Number(string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

        DateOnly? Valid(int year)
        {
            int day = Number("day");
            return month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
        }
    }

    // One line with single spaces and plain apostrophes, so that a pattern need not care where a line was broken.
    private static string Flat(string text) =>
        PlainText.Clean(text.Length <= MaxText ? text : text[..MaxText]).Replace((char)0x2019, '\'');

    private static Regex Pattern(string pattern) =>
        new(pattern, RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(5));
}

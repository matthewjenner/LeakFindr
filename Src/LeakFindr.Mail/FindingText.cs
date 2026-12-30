using System.Globalization;

namespace LeakFindr.Mail;

/// <summary>How findings read, the same wherever they are shown.</summary>
public static class FindingText
{
    public static string Describe(SubscriptionFound found)
    {
        string price = found.Price is null ? "price not clear" : found.Price.ToString();
        string rhythm = found.Rhythm == Rhythm.Unknown ? "" : " " + found.Rhythm.ToString().ToLowerInvariant();
        if (found is { Price: not null, Rhythm: Rhythm.Weekly or Rhythm.Monthly or Rhythm.Quarterly })
            rhythm += $" ({found.Price with { Amount = found.CostPerYear }} a year)";
        string next = found.Next is null ? "" : (found.NextIsGuess ? ", next about " : ", next ") + Day(found.Next);
        return price + rhythm + next + ", last mail " + Day(found.LastMail);
    }

    public static string Why(SubscriptionFound found) => found switch
    {
        { Doubt: not Doubt.None } => Warning(found.Doubt),
        { Canceled: true } => "Looks canceled already.",
        { Reason: SubscriptionReason.TrialEnds } => "A trial is ending.",
        { Reason: SubscriptionReason.SteadyReceipts } => "Receipts for the same amount keep coming.",
        _ => "Its mail says that it renews.",
    };

    public static string Describe(JunkFound found) =>
        $"{found.Messages} {(found.Messages == 1 ? "message" : "messages")}, about {Math.Max(1, Math.Round(found.PerMonth)).ToString(CultureInfo.InvariantCulture)} a month, last {Day(found.LastMail)}";

    public static string Advice(JunkFound found) => found switch
    {
        { Doubt: not Doubt.None } => Warning(found.Doubt),
        { CanUnsubscribe: false } => "Offers no way to unsubscribe: block it.",
        _ => found.UnsubscribeBy switch
        {
            UnsubscribeBy.OneClick => "Can be unsubscribed with one click.",
            UnsubscribeBy.Page => "Unsubscribe on its web page.",
            UnsubscribeBy.Mail => "Unsubscribe by sending it a mail.",
            _ => "Unsubscribe with the link in its text.",
        } + (found.HasAccount ? " You also seem to have an account there, which stays." : ""),
    };

    /// <summary>How many senders can be unsubscribed from, and how. Safe to share.</summary>
    public static string Ways(IReadOnlyList<JunkFound> junk)
    {
        JunkFound[] real = [.. junk.Where(j => j.Doubt == Doubt.None)];
        return string.Join('\n',
            Line("One click", By(UnsubscribeBy.OneClick)),
            Line("Web page", By(UnsubscribeBy.Page)),
            Line("By mail", By(UnsubscribeBy.Mail)),
            Line("Only a link in the text", By(UnsubscribeBy.None)),
            Line("No way", real.Where(j => !j.CanUnsubscribe)),
            Line("Suspicious", junk.Where(j => j.Doubt != Doubt.None)));

        IEnumerable<JunkFound> By(UnsubscribeBy by) => real.Where(j => j.CanUnsubscribe && j.UnsubscribeBy == by);

        static string Line(string way, IEnumerable<JunkFound> those) =>
            $"{way}: {those.Count()} senders, {those.Sum(j => j.Recent)} messages in the last 3 months";
    }

    /// <summary>What a period leaves out, or null for nothing.</summary>
    public static string? Older(int count) => count == 0 ? null : $"{count} with only older mail not shown.";

    public static string Chosen(IReadOnlyCollection<JunkFound> chosen) => chosen.Count == 0
        ? "None ticked."
        : $"{chosen.Count} ticked, {chosen.Count(j => j.UnsubscribeBy == UnsubscribeBy.OneClick)} of them with one click.";

    public static string Describe(Priority priority) => priority switch
    {
        Priority.First => "Move first: money, health, phone, or what guards other accounts",
        Priority.Soon => "Then: they charge you or have a password",
        _ => "Whenever you like",
    };

    public static string Describe(AccountFound found) => "last wrote to the old address " + Day(found.LastMail);

    /// <summary>What went wrong. Of an unexpected error only the kind: its message could quote the mail.</summary>
    public static string Problem(Exception error) => error is MailFileException ? error.Message : error.GetType().Name;

    private static string Warning(Doubt doubt) => doubt == Doubt.FailedCheck
        ? "SUSPICIOUS: it did not come from who it says. Click nothing in it, and block it."
        : "SUSPICIOUS: a company does not bill from a personal address. Click nothing in it, and block it.";

    private static string Day(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "unknown";
}

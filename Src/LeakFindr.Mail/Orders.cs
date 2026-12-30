namespace LeakFindr.Mail;

/// <summary>A way to sort a list.</summary>
/// <param name="Name">What it is called on the screen, and in the settings.</param>
/// <param name="Sort">What has no date or price comes last, whichever way it goes. Equals stay in the order they were found.</param>
public sealed record Order<T>(string Name, Func<IEnumerable<T>, IEnumerable<T>> Sort);

/// <summary>The ways to sort each list. The first is the one it is found in.</summary>
public static class Orders
{
    private const string Newest = "Last mail, newest first";
    private const string Oldest = "Last mail, oldest first";
    private const string ByName = "Name";

    public static IReadOnlyList<Order<SubscriptionFound>> Subscriptions { get; } =
    [
        new("Suggested", all => all),
        new("Cost per year, highest first", all => all.OrderBy(s => s.Price is null).ThenByDescending(s => s.CostPerYear)),
        new("Price, highest first", all => all.OrderBy(s => s.Price is null).ThenByDescending(s => s.Price?.Amount)),
        new("Price, lowest first", all => all.OrderBy(s => s.Price is null).ThenBy(s => s.Price?.Amount)),
        new("Next charge, soonest first", all => all.OrderBy(s => s.Next is null).ThenBy(s => s.Next)),
        new(Newest, all => all.OrderByDescending(s => s.LastMail)),
        new(Oldest, all => all.OrderBy(s => s.LastMail is null).ThenBy(s => s.LastMail)),
        new(ByName, all => all.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)),
    ];

    public static IReadOnlyList<Order<JunkFound>> Junk { get; } =
    [
        new("Most a month", all => all),
        new("Most messages in all", all => all.OrderByDescending(j => j.Messages)),
        new("Can unsubscribe first", all => all.OrderByDescending(j => j.CanUnsubscribe && j.Doubt == Doubt.None).ThenByDescending(j => j.UnsubscribeBy)),
        new(Newest, all => all.OrderByDescending(j => j.LastMail)),
        new(Oldest, all => all.OrderBy(j => j.LastMail is null).ThenBy(j => j.LastMail)),
        new(ByName, all => all.OrderBy(j => j.Name, StringComparer.OrdinalIgnoreCase)),
    ];

    /// <summary>Within each priority: what to move first stays first.</summary>
    public static IReadOnlyList<Order<AccountFound>> Accounts { get; } =
    [
        new(Newest, all => all),
        new(Oldest, all => all.OrderBy(a => a.LastMail is null).ThenBy(a => a.LastMail)),
        new(ByName, all => all.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)),
    ];
}

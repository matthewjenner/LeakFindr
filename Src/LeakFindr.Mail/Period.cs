namespace LeakFindr.Mail;

/// <summary>How far back a sender's last mail may be for it to be listed.</summary>
/// <param name="Name">What it is called on the screen, and in the settings.</param>
/// <param name="Months">Null for any time.</param>
public sealed record Period(string Name, int? Months)
{
    /// <summary>Where the list starts until another one is chosen.</summary>
    public const int Usual = 2;

    public static IReadOnlyList<Period> All { get; } =
    [
        new("Last 3 months", 3),
        new("Last 12 months", 12),
        new("Last 3 years", 36),
        new("Last 5 years", 60),
        new("Any time", null),
    ];

    /// <summary>A date that is not known is never a reason to hide something.</summary>
    public bool Has(DateOnly? lastMail, DateOnly today) => Months is not { } months || lastMail is not { } date || date >= today.AddMonths(-months);
}

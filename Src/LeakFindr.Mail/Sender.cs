namespace LeakFindr.Mail;

/// <summary>Why a sender should not be trusted.</summary>
public enum Doubt
{
    None,

    /// <summary>The receiving server found that it did not come from who it says it is from.</summary>
    FailedCheck,

    /// <summary>It bills like a company but writes from an address anyone can get for free.</summary>
    PersonalAddress,
}

/// <summary>
/// Who a message counts for. A company that writes from its own domain is one sender, whatever the address. A name that
/// has nothing to do with the domain is one of many that send through a shared service, so there the address counts.
/// </summary>
/// <param name="Id">The domain or the address: what cannot be made up as easily as a name.</param>
internal sealed record Sender(string Id, bool FailedCheck)
{
    // The first part of domains where anyone can have an address.
    private static readonly HashSet<string> PersonalMail =
        ["aol", "fastmail", "gmail", "gmx", "googlemail", "hotmail", "icloud", "live", "mail", "msn", "outlook", "proton", "protonmail", "yahoo", "ymail", "zoho"];

    // Country domains that are divided once more, as in example.co.uk.
    private static readonly HashSet<string> SecondLevel = ["ac", "co", "com", "edu", "gov", "net", "org"];

    public bool IsPersonal => PersonalMail.Contains(Label(DomainOf(Id)));

    public static Sender Of(MailMessage message)
    {
        string domain = DomainOf(message.SenderAddress);
        string label = Letters(Label(domain));
        string name = Letters(message.SenderName);
        bool own = !PersonalMail.Contains(label) && label.Length > 0 && name.Length > 0
            && (name.Contains(label, StringComparison.Ordinal) || name.Length > 2 && label.Contains(name, StringComparison.Ordinal));
        return new Sender(own ? domain : message.SenderAddress, message.SenderCheck == SenderCheck.Failed);
    }

    /// <summary>The part of an address that is registered: example.com for news.example.com.</summary>
    public static string DomainOf(string address)
    {
        string[] parts = address[(address.LastIndexOf('@') + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries);
        int keep = parts.Length > 2 && parts[^1].Length == 2 && SecondLevel.Contains(parts[^2]) ? 3 : 2;
        return string.Join('.', parts.TakeLast(keep));
    }

    /// <summary>
    /// Whether two addresses reach the same mailbox: anything after a plus sign is ignored, and so are dots where the
    /// mail service ignores them.
    /// </summary>
    public static bool SameMailbox(string one, string other) => Mailbox(one) == Mailbox(other);

    private static string Mailbox(string address)
    {
        address = address.Trim().ToLowerInvariant();
        int at = address.LastIndexOf('@');
        if (at < 0)
            return address;
        string name = address[..at].Split('+')[0];
        return (Label(address[(at + 1)..]) is "gmail" or "googlemail" ? name.Replace(".", "", StringComparison.Ordinal) : name) + address[at..];
    }

    private static string Label(string domain) => domain.Split('.')[0];

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}

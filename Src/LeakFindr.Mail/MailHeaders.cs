using System.Text;
using System.Text.RegularExpressions;

namespace LeakFindr.Mail;

/// <summary>The lines a message gathered on its way, newest first. Only some of them can be believed.</summary>
internal sealed partial class MailHeaders
{
    private const int MaxLength = 256 * 1024;
    private const int MaxAddresses = 100;

    private readonly List<(string Name, string Value)> _lines = [];

    public MailHeaders(string text)
    {
        if (text.Length > MaxLength)
            text = text[..MaxLength];
        string name = "";
        var value = new StringBuilder();
        foreach (ReadOnlySpan<char> raw in text.AsSpan().EnumerateLines())
        {
            // A line that starts with a space goes on with the one before.
            if (raw.Length > 0 && raw[0] is ' ' or '\t')
            {
                value.Append(' ').Append(raw.Trim());
                continue;
            }
            Keep();
            int colon = raw.IndexOf(':');
            name = colon > 0 ? raw[..colon].Trim().ToString() : "";
            value.Clear().Append(colon > 0 ? raw[(colon + 1)..].Trim() : default);
        }
        Keep();

        void Keep()
        {
            if (name.Length > 0)
                _lines.Add((name, value.ToString()));
        }
    }

    public bool Any => _lines.Count > 0;

    public bool CanUnsubscribe => First("List-Unsubscribe") is { Length: > 0 };

    /// <summary>
    /// One click only when the sender passed the check and signed both headers, as RFC 8058 demands: others could have been
    /// added by anyone on the way, and could point anywhere.
    /// </summary>
    public UnsubscribeBy UnsubscribeBy
    {
        get
        {
            UnsubscribeBy best = UnsubscribeBy.None;
            bool oneClick = SenderCheck == SenderCheck.Passed
                && First("List-Unsubscribe-Post")?.Trim().Equals("List-Unsubscribe=One-Click", StringComparison.OrdinalIgnoreCase) == true
                && SignedUnsubscribe;
            foreach (Match match in InBrackets().Matches(First("List-Unsubscribe") ?? "").Take(MaxAddresses))
            {
                // A long address can be spread over several lines, and is one all the same.
                string address = string.Concat(match.Groups[1].Value.Where(c => !char.IsWhiteSpace(c)));
                if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri))
                    continue;
                UnsubscribeBy found = uri.Scheme == Uri.UriSchemeMailto ? UnsubscribeBy.Mail
                    : !IsWebsite(uri) ? UnsubscribeBy.None
                    : oneClick && uri.Scheme == Uri.UriSchemeHttps ? UnsubscribeBy.OneClick
                    : UnsubscribeBy.Page;
                if (found > best)
                    best = found;
            }
            return best;
        }
    }

    public bool IsBulk =>
        CanUnsubscribe || First("List-Id") is not null || First("Precedence")?.Trim().ToLowerInvariant() is "bulk" or "list";

    /// <summary>
    /// The newest result, which the receiving server added. Older ones may have been written by the sender.
    /// </summary>
    public SenderCheck SenderCheck
    {
        get
        {
            string result = First("Authentication-Results") ?? "";
            Match match = Dmarc().Match(result);
            return !match.Success ? SenderCheck.Unknown
                : match.Groups[1].Value.Equals("pass", StringComparison.OrdinalIgnoreCase) ? SenderCheck.Passed
                : match.Groups[1].Value.Equals("fail", StringComparison.OrdinalIgnoreCase) ? SenderCheck.Failed
                : SenderCheck.Unknown;
        }
    }

    /// <summary>The address in From. A name can hold another address to mislead, so the one in brackets counts.</summary>
    public string? From
    {
        get
        {
            string from = First("From") ?? "";
            int open = from.LastIndexOf('<');
            return AddressesIn(open >= 0 ? from[open..] : from).FirstOrDefault();
        }
    }

    public string? Date => First("Date");

    public string? MessageId => First("Message-ID");

    public IEnumerable<string> Recipients => _lines
        .Where(l => l.Name.ToLowerInvariant() is "delivered-to" or "x-original-to" or "to" or "cc")
        .SelectMany(l => AddressesIn(l.Value))
        .Distinct()
        .Take(MaxAddresses);

    public static IEnumerable<string> AddressesIn(string text) =>
        Address().Matches(text).Take(MaxAddresses).Select(m => PlainText.Clean(m.Value).ToLowerInvariant());

    private string? First(string name) => All(name).FirstOrDefault();

    /// <summary>
    /// A signature that the receiving server found valid covers both headers. Each may be there only once: a signature does
    /// not cover one that was put on top later.
    /// </summary>
    private bool SignedUnsubscribe
    {
        get
        {
            if (All("List-Unsubscribe").Count() != 1 || All("List-Unsubscribe-Post").Count() != 1)
                return false;
            string[] valid = [.. (First("Authentication-Results") ?? "").Split(';')
                .Where(r => ValidSignature().IsMatch(r)).SelectMany(r => SignedBy().Matches(r)).Select(m => m.Groups[1].Value)];
            return All("DKIM-Signature").Take(MaxAddresses).Any(signature =>
            {
                string[] parts = signature.Split(';', StringSplitOptions.TrimEntries);
                string domain = Part("d");
                string[] covered = Part("h").Split(':', StringSplitOptions.TrimEntries);
                return domain.Length > 0
                    && valid.Any(v => v.Equals(domain, StringComparison.OrdinalIgnoreCase) || v.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                    && covered.Contains("List-Unsubscribe", StringComparer.OrdinalIgnoreCase)
                    && covered.Contains("List-Unsubscribe-Post", StringComparer.OrdinalIgnoreCase);

                string Part(string name) => parts.Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries))
                    .FirstOrDefault(p => p.Length == 2 && p[0] == name)?[1] ?? "";
            });
        }
    }

    private IEnumerable<string> All(string name) =>
        _lines.Where(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(l => l.Value);

    [GeneratedRegex(@"\bdkim=pass\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ValidSignature();

    // Servers name the signer as a domain, or as an address in it that can lack the part before the @.
    [GeneratedRegex(@"\bheader\.(?:d=|i=[^\s@;]{0,64}@)([a-z0-9][a-z0-9.-]{0,252})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SignedBy();

    /// <summary>Not a number or a bare name, which could be something in the home network.</summary>
    private static bool IsWebsite(Uri uri) =>
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && uri.HostNameType is not (UriHostNameType.IPv4 or UriHostNameType.IPv6 or UriHostNameType.Basic or UriHostNameType.Unknown)
        && uri.Host.Contains('.') && uri.UserInfo.Length == 0;

    [GeneratedRegex("<([^<>]+)>")]
    private static partial Regex InBrackets();

    [GeneratedRegex(@"\bdmarc=([a-z]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Dmarc();

    // Lengths are those mail allows, which also keeps the search short.
    [GeneratedRegex(@"[^\s<>""'(),;:@\[\]]{1,64}@[a-z0-9][a-z0-9.-]{0,252}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}

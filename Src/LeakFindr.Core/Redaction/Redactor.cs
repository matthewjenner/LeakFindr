using System.Text.RegularExpressions;

namespace LeakFindr.Core.Redaction;

/// <summary>
/// Masks secrets and account numbers. It sits in front of every log line, error message and model a front end gets.
/// </summary>
/// <remarks>
/// It errs on the side of masking: a harmless long number shown as "...1234" costs nothing, a missed one does.
/// Order matters: whole blocks and headers first, so that no rule leaves part of a secret behind.
/// </remarks>
public static partial class Redactor
{
    public const string Mask = "<redacted>";
    public const string EmailMask = "<email>";
    public const string UserFolderMask = "%USERPROFILE%";

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        text = PemBlock().Replace(text, Mask);
        text = AuthorizationHeader().Replace(text, "${key}" + Mask);
        text = AuthorizationScheme().Replace(text, "${scheme} " + Mask);
        text = UrlUserInfo().Replace(text, "${scheme}" + Mask + "@");
        text = UrlQuery().Replace(text, "${url}?" + Mask);
        text = NamedSecret().Replace(text, "${key}" + Mask);
        text = ProviderToken().Replace(text, Mask);
        text = UserFolder().Replace(text, UserFolderMask);
        text = Email().Replace(text, EmailMask);
        text = LongToken().Replace(text, Mask);
        text = SocialSecurityNumber().Replace(text, Mask);
        text = SpacedNumber().Replace(text, m => LastFour(m.Value));
        text = GroupedNumber().Replace(text, m => LastFour(m.Value));
        text = LongNumber().Replace(text, m => LastFour(m.Value));
        return text;
    }

    /// <summary>The last four digits, the most of an account or card number that is ever shown.</summary>
    public static string LastFour(string? number)
    {
        string digits = new((number ?? "").Where(char.IsAsciiDigit).ToArray());
        // A number this short would be shown whole, or nearly.
        return digits.Length < 6 ? "...." : "..." + digits[^4..];
    }

    // Also a block that was cut off before its END line.
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]+-----.*?(-----END [A-Z0-9 ]+-----|\z)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex PemBlock();

    [GeneratedRegex(@"(?<key>\b(?:proxy-)?authorization[""']?\s*[:=]\s*)[^\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex AuthorizationHeader();

    [GeneratedRegex(@"\b(?<scheme>basic|bearer)\s+[a-z0-9+/=._~-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex AuthorizationScheme();

    [GeneratedRegex(@"(?<scheme>\b[a-z][a-z0-9+.-]*://)[^\s/@]+@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlUserInfo();

    [GeneratedRegex(@"(?<url>\b[a-z][a-z0-9+.-]*://[^\s?#""'<>]+)[?#][^\s""'<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlQuery();

    // key=value, key: value and "key": "value", for the names secrets travel under.
    [GeneratedRegex(
        @"(?<key>[a-z0-9_-]*(?:password|passwd|secret|token|api[_-]?key|access[_-]?key|private[_-]?key|credential|signature|cookie)[""']?\s*[=:]\s*)(?!<redacted>)(?:""[^""]*""|'[^']*'|[^\s,;&""']+)",
        RegexOptions.IgnoreCase)]
    private static partial Regex NamedSecret();

    // Teller: token_..., test_token_...; Plaid: access-sandbox-..., public-production-..., link-...
    [GeneratedRegex(@"(?:test_)?(?:token|tkn)_[a-z0-9]{6,}|\b(?:access|public|link)-(?:sandbox|development|production)-[a-z0-9-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderToken();

    // C:\Users\<name>; Windows' shared Public folder is not a person's.
    [GeneratedRegex(@"\b[a-z]:[\\/]+users[\\/]+(?!public\b)[^\\/\s""'<>|:*?]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolder();

    [GeneratedRegex(@"\b[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Email();

    // Anything long that mixes letters and digits without a break: keys, hashes, base64. Plaid's client IDs have 24.
    [GeneratedRegex(@"(?<![A-Za-z0-9+/_=-])(?=[A-Za-z+/_=-]*[0-9])(?=[0-9+/_=-]*[A-Za-z])[A-Za-z0-9+/_=-]{24,}")]
    private static partial Regex LongToken();

    [GeneratedRegex(@"(?<!\d)\d{3}-\d{2}-\d{4}(?!\d)")]
    private static partial Regex SocialSecurityNumber();

    // 13 digits or more, however they are grouped: cards.
    [GeneratedRegex(@"\d(?:[ -]?\d){12,}")]
    private static partial Regex SpacedNumber();

    [GeneratedRegex(@"\d{4}(?:[ -]\d{4}){2,}")]
    private static partial Regex GroupedNumber();

    [GeneratedRegex(@"\d{8,}")]
    private static partial Regex LongNumber();
}

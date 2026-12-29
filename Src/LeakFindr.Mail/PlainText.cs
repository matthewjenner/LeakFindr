using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LeakFindr.Mail;

/// <summary>Turns what a stranger wrote into text that is safe to search and to show.</summary>
internal static class PlainText
{
    /// <summary>Far more than any receipt or notice.</summary>
    private const int MaxText = 200_000;

    private const int MaxHtml = 1_000_000;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    // This engine never backtracks, so no message can be written to make it run for ages.
    private const RegexOptions Safe = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

    private static readonly Regex Hidden = new(
        "<script[^>]*>.*?</script *>|<style[^>]*>.*?</style *>|<head[^>]*>.*?</head *>|<!--.*?-->", Safe, Patience);
    private static readonly Regex Breaks = new("<(br|/p|/div|/tr|/li|/h[1-6]|/table)[^>]*>", Safe, Patience);
    private static readonly Regex Tags = new("<[^>]*>", Safe, Patience);

    public static string FromHtml(string html)
    {
        try
        {
            string text = Hidden.Replace(Cut(html, MaxHtml), " ");
            text = Breaks.Replace(text, "\n");
            text = Tags.Replace(text, " ");
            return Clean(WebUtility.HtmlDecode(text), keepLines: true);
        }
        catch (RegexMatchTimeoutException)
        {
            return "";
        }
    }

    /// <summary>
    /// Drops control and invisible characters: they could steer a terminal, turn text around, or hide a word from a
    /// search. Runs of spaces become one.
    /// </summary>
    public static string Clean(string text, bool keepLines = false)
    {
        text = Cut(text, MaxText);
        var clean = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            char last = clean.Length == 0 ? '\n' : clean[^1];
            if (keepLines && rune.Value == '\n')
            {
                if (last != '\n')
                    clean.Append('\n');
            }
            else if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                if (last is not (' ' or '\n'))
                    clean.Append(' ');
            }
            else if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse))
            {
                clean.Append(rune.ToString());
            }
        }
        return clean.ToString().Trim();
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}

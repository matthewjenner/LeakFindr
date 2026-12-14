using System.Globalization;
using System.Text.RegularExpressions;
using LeakFindr.Core.Data;
using LeakFindr.Core.Redaction;

namespace LeakFindr.Core.Reports;

/// <summary>How amounts are written, the same everywhere.</summary>
public static class Money
{
    private static readonly CultureInfo UnitedStates = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Without cents, where there is little room.</summary>
    public static string Whole(decimal amount)
    {
        decimal rounded = Math.Round(amount, MidpointRounding.AwayFromZero);
        return (rounded < 0 ? "-" : "") + Math.Abs(rounded).ToString("$#,##0", UnitedStates);
    }

    public static string Format(decimal amount) =>
        amount < 0 ? "-" + (-amount).ToString("$#,##0.00", UnitedStates) : amount.ToString("$#,##0.00", UnitedStates);
}

/// <summary>What counts as spending, and what things are called. Categories are Plaid's; imports are mapped to them.</summary>
public static partial class Spending
{
    public const string CardPayment = "LOAN_PAYMENTS_CREDIT_CARD_PAYMENT";
    public const string LoanPayments = "LOAN_PAYMENTS";
    public const string Other = "OTHER";

    /// <summary>
    /// Money moving between one's own accounts, or paying off a card whose purchases are already counted. Counting it
    /// would count the same money twice.
    /// </summary>
    /// <param name="onCreditCard">
    /// The transaction is on a credit card. A "loan payment" there is the card itself being paid, which Plaid does not
    /// always say in the detailed category.
    /// </param>
    public static bool IsMovement(Transaction transaction, bool onCreditCard = false) =>
        transaction.Category is "TRANSFER_IN" or "TRANSFER_OUT"
        || transaction.DetailedCategory == CardPayment
        || (onCreditCard && transaction.Category == LoanPayments);

    public static bool IsIncome(Transaction transaction) => transaction.Category == "INCOME";

    /// <summary>FOOD_AND_DRINK becomes "Food and drink".</summary>
    public static string CategoryName(string? category)
    {
        // Redacted before anything else: changed text may no longer look like the secret it holds.
        string text = Redactor.Redact(string.IsNullOrWhiteSpace(category) ? Other : category.Trim()).Replace('_', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>The merchant's name, or the statement text without its reference numbers. Redacted.</summary>
    public static string MerchantName(Transaction transaction)
    {
        if (!string.IsNullOrWhiteSpace(transaction.Merchant))
            return Redactor.Redact(transaction.Merchant.Trim());
        string tidy = Spaces().Replace(Reference().Replace(Redactor.Redact(transaction.Description), " "), " ").Trim();
        return tidy.Length > 0 ? tidy : "Unknown";
    }

    /// <summary>The same for two spellings of one merchant, and for the same merchant at two banks.</summary>
    internal static string MerchantKey(Transaction transaction) => NotLetters().Replace(MerchantName(transaction).ToUpperInvariant(), "") is { Length: > 0 } key
        ? key
        : MerchantName(transaction).ToUpperInvariant();

    // Words with a digit in them, and the marks around store and order numbers.
    [GeneratedRegex(@"\S*\d\S*|[#*]+")]
    private static partial Regex Reference();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[^\p{L}]+")]
    private static partial Regex NotLetters();
}

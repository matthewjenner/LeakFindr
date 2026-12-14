namespace LeakFindr.Tests;

/// <summary>
/// Fake secrets and account numbers that must never come out of anything: logs, errors, output, files, view models.
/// Built at run time, so that gitleaks can stay strict about the shapes in this repository.
/// </summary>
internal static class Canary
{
    private static readonly string Body = "canary" + "7q2x" + "9w4k";
    public static readonly string Token = "test_" + "token_" + Body;
    public static readonly string Card = string.Concat("4111", "1111", "1111", "1234");
    public static readonly string SpacedCard = string.Join(' ', "4111", "1111", "1111", "1234");
    public static readonly string DashedCard = string.Join('-', "4111", "1111", "1111", "1234");
    public static readonly string Account = string.Concat("0009", "8765", "4321");
    public static readonly string Key = "-----BEGIN " + "PRIVATE KEY-----\nCANARYKEYBODY\n-----END " + "PRIVATE KEY-----";

    private static readonly string EncodedToken = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Token + ":"));

    public static readonly string[] All =
        [Token, Body, Card, SpacedCard, DashedCard, Account, "CANARYKEYBODY", EncodedToken];

    /// <summary>Ways a careless message could carry every one of them.</summary>
    public static readonly string[] Leaks =
    [
        "Authorization: Basic " + EncodedToken,
        "sent Bearer " + Token + " to the provider",
        "GET https://" + Token + ":@api.example.invalid/accounts failed",
        "GET https://api.example.invalid/accounts?access_token=" + Token + "&count=5 failed",
        "{\"accessToken\":\"" + Token + "\",\"id\":1}",
        "enrollment " + Token,
        "cards " + SpacedCard + " and " + DashedCard + " and " + Card,
        "account_number=" + Account + " acct" + Account,
        "could not parse " + Key,
    ];

    public static void AssertAbsent(string text)
    {
        // The message names the canary by position only: a failing test must not print a secret either.
        for (int i = 0; i < All.Length; i++)
            Assert.False(text.Contains(All[i], StringComparison.OrdinalIgnoreCase), $"Canary {i} leaked.");
    }
}

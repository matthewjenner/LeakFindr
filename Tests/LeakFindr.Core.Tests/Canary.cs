namespace LeakFindr.Tests;

/// <summary>
/// Fake secrets and account numbers that must never come out of anything: logs, errors, output, files, view models.
/// Built at run time, so that gitleaks can stay strict about the shapes in this repository.
/// </summary>
internal static class Canary
{
    private static readonly string Body = "canary7q" + "-2x9w-4k1m-" + "8z3p5v6t";

    /// <summary>Shaped like Plaid's access and public tokens, API secret and client ID.</summary>
    public static readonly string Token = "access-" + "sandbox-" + Body;
    public static readonly string PublicToken = "public-" + "sandbox-" + Body;
    public static readonly string ApiSecret = string.Concat("c4a4a", "7f2e9", "b1d83", "c6057", "ae94f", "0b1d2");
    public static readonly string ClientId = string.Concat("5fca", "4a7e", "91b0", "3d62", "c8f5", "a4e7");

    public static readonly string Card = string.Concat("4111", "1111", "1111", "1234");
    public static readonly string SpacedCard = string.Join(' ', "4111", "1111", "1111", "1234");
    public static readonly string DashedCard = string.Join('-', "4111", "1111", "1111", "1234");
    public static readonly string Account = string.Concat("0009", "8765", "4321");
    public static readonly string Key = "-----BEGIN " + "PRIVATE KEY-----\nCANARYKEYBODY\n-----END " + "PRIVATE KEY-----";

    private static readonly string EncodedToken = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Token + ":"));

    public static readonly string[] All =
        [Token, Body, PublicToken, ApiSecret, ClientId, Card, SpacedCard, DashedCard, Account, "CANARYKEYBODY", EncodedToken];

    /// <summary>Ways a careless message could carry every one of them.</summary>
    public static readonly string[] Leaks =
    [
        "Authorization: Basic " + EncodedToken,
        "sent Bearer " + Token + " to the provider",
        "GET https://" + Token + ":@api.example.invalid/accounts failed",
        "GET https://api.example.invalid/accounts?access_token=" + Token + "&count=5 failed",
        "{\"accessToken\":\"" + Token + "\",\"id\":1}",
        "exchanged " + PublicToken + " for " + Token,
        "keys " + ClientId + " and " + ApiSecret,
        "{\"client_id\":\"" + ClientId + "\",\"secret\":\"" + ApiSecret + "\"}",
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

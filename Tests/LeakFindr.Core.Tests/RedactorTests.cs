using LeakFindr.Core.Redaction;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

public sealed class RedactorTests
{
    [Fact]
    public void AccountAndCardNumbersKeepTheirLastFour()
    {
        foreach (string card in new[] { Canary.Card, Canary.SpacedCard, Canary.DashedCard })
            Redactor.Redact("card " + card + " ok").Should().Be("card ...1234 ok");
        Redactor.Redact("acct" + Canary.Account).Should().Be("acct...4321");
    }

    [Theory]
    [InlineData("password=hunter2 next", "password=<redacted> next")]
    [InlineData("client_secret: 'a b c' next", "client_secret: <redacted> next")]
    [InlineData("{\"refreshToken\": \"abc\"}", "{\"refreshToken\": <redacted>}")]
    [InlineData("Authorization: Digest a, b\nHost: x", "Authorization: <redacted>\nHost: x")]
    [InlineData("https://api.example.invalid/a?x=1#y", "https://api.example.invalid/a?<redacted>")]
    [InlineData("mail someone@example.invalid", "mail <email>")]
    [InlineData("C:\\Users\\someone\\x.txt", "%USERPROFILE%\\x.txt")]
    [InlineData("ssn 123-45-6789", "ssn <redacted>")]
    public void SecretsAndPersonalDetailsAreMasked(string text, string expected) =>
        Redactor.Redact(text).Should().Be(expected);

    [Theory]
    [InlineData("Synced 42 transactions for Everyday Checking ...1234")]
    [InlineData("2026-12-14 13:55 report: $1,234.56 at Coffee Shop, monthly")]
    [InlineData("HttpRequestException: Response status code does not indicate success: 401 (Unauthorized).")]
    [InlineData("https://api.example.invalid/accounts")]
    public void OrdinaryTextIsLeftAlone(string text) => Redactor.Redact(text).Should().Be(text);

    [Fact]
    public void ACutOffKeyIsMaskedToTheEnd() =>
        Redactor.Redact("x " + Canary.Key[..40]).Should().Be("x <redacted>");

    [Theory]
    [InlineData(null, "....")]
    [InlineData("1234", "....")]
    [InlineData("123456", "...3456")]
    public void LastFourNeverShowsAShortNumberWhole(string? number, string expected) =>
        Redactor.LastFour(number).Should().Be(expected);

    [Fact]
    public void RedactingTwiceChangesNothing()
    {
        foreach (string leak in Canary.Leaks)
        {
            string once = Redactor.Redact(leak);
            Redactor.Redact(once).Should().Be(once);
        }
    }
}

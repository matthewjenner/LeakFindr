using System.Net;
using System.Text;
using System.Text.Json;
using LeakFindr.Core;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Secrets;
using LeakFindr.Core.Services;
using LeakFindr.Platform.Plaid;
using LeakFindr.Tests;

namespace LeakFindr.Platform.Tests;

/// <summary>The Plaid client against scripted answers: what it sends, how it reads, and that nothing leaks.</summary>
public sealed class PlaidClientTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LinkingAsksForAllTheHistoryThereIs()
    {
        // Fixed when linking: less would mean using up another connection later.
        var plaid = new FakePlaid("""{"link_token":"synthetic","hosted_link_url":"https://secure.plaid.com/hl/x"}""");
        using LinkSession session = await plaid.Client().StartLinkAsync(Stop);
        session.Page.Host.Should().Be("secure.plaid.com");
        plaid.Url.Should().Be("https://sandbox.plaid.com/link/token/create");
        JsonElement sent = plaid.Sent;
        sent.GetProperty("transactions").GetProperty("days_requested").GetInt32().Should().Be(730);
        sent.GetProperty("products").EnumerateArray().Select(p => p.GetString()).Should().Equal("transactions");
        sent.GetProperty("hosted_link").ValueKind.Should().Be(JsonValueKind.Object);
        sent.GetProperty("client_id").GetString().Should().Be(Canary.ClientId);
        sent.GetProperty("secret").GetString().Should().Be(Canary.ApiSecret);
    }

    [Fact]
    public async Task ReconnectingSendsTheExistingTokenAndNoProducts()
    {
        var plaid = new FakePlaid("""{"link_token":"synthetic","hosted_link_url":"https://secure.plaid.com/hl/x"}""");
        using SecretBytes access = Secret(Canary.Token);
        using LinkSession session = await plaid.Client().StartReconnectAsync(access, Stop);
        plaid.Sent.GetProperty("access_token").GetString().Should().Be(Canary.Token);
        plaid.Sent.TryGetProperty("products", out _).Should().BeFalse();
    }

    [Fact]
    public async Task LiveGoesToProduction()
    {
        var plaid = new FakePlaid("""{"link_token":"synthetic","hosted_link_url":"https://secure.plaid.com/hl/x"}""");
        using LinkSession session = await plaid.Client(live: true).StartLinkAsync(Stop);
        plaid.Url.Should().StartWith("https://production.plaid.com/");
    }

    [Theory]
    [InlineData("""{}""", LinkState.Waiting)]
    [InlineData("""{"link_sessions":[]}""", LinkState.Waiting)]
    [InlineData("""{"link_sessions":[{"finished_at":null}]}""", LinkState.Waiting)]
    [InlineData("""{"link_sessions":[{"finished_at":"x","exit":{"error":null}}]}""", LinkState.Abandoned)]
    [InlineData("""{"link_sessions":[{"finished_at":"x","exit":{}},{"finished_at":null}]}""", LinkState.Waiting)]
    [InlineData("""{"link_sessions":[{"finished_at":"x","exit":null}]}""", LinkState.Finished)]
    public async Task ProgressIsRead(string answer, LinkState expected)
    {
        using var session = new LinkSession(Secret("synthetic"), new Uri("https://secure.plaid.com/hl/x"));
        LinkProgress progress = await new FakePlaid(answer).Client().CheckLinkAsync(session, Stop);
        progress.Should().Be(new LinkProgress(expected));
    }

    [Fact]
    public async Task AFinishedLinkGivesTheLoginAndItsAccounts()
    {
        var plaid = new FakePlaid($$"""
            {"link_sessions":[{"finished_at":"x","results":{"item_add_results":[{"public_token":"{{Canary.PublicToken}}",
            "institution":{"name":"Synthetic Bank","institution_id":"ins_9"},
            "accounts":[{"id":"a1","name":"Checking","mask":"0001","type":"depository","subtype":"checking"}]}]
            }
            }]}
            """);
        using var session = new LinkSession(Secret("synthetic"), new Uri("https://secure.plaid.com/hl/x"));
        using LinkedLogin login = (await plaid.Client().CheckLinkAsync(session, Stop)).Login!;
        login.InstitutionId.Should().Be("ins_9");
        login.InstitutionName.Should().Be("Synthetic Bank");
        login.Accounts.Should().ContainSingle().Which.LastFour.Should().Be("0001");
        Encoding.UTF8.GetString(login.PublicToken.Span).Should().Be(Canary.PublicToken);
        Canary.AssertAbsent(login.ToString());
    }

    [Fact]
    public async Task TheExchangeGivesTheTokenAsBytes()
    {
        var plaid = new FakePlaid($$"""{"access_token":"{{Canary.Token}}","item_id":"item1"}""");
        using SecretBytes publicToken = Secret(Canary.PublicToken);
        using NewAccess access = await plaid.Client().ExchangeAsync(publicToken, Stop);
        access.ConnectionId.Should().Be("item1");
        Encoding.UTF8.GetString(access.Token.Span).Should().Be(Canary.Token);
        Canary.AssertAbsent(access.ToString());
    }

    [Fact]
    public async Task ChangesAreRead()
    {
        var plaid = new FakePlaid("""
            {"added":[{"transaction_id":"t1","account_id":"a1","date":"2026-12-02","authorized_date":"2026-12-01","amount":15.49,
              "iso_currency_code":"USD","name":"SYNTHETIC STREAM 123","merchant_name":"Synthetic Stream","merchant_entity_id":"m1",
              "personal_finance_category":{"primary":"ENTERTAINMENT","detailed":"X"},"pending":false}],
             "modified":[{"transaction_id":"t2","account_id":"a1","date":"2026-12-03","authorized_date":null,"amount":-100,
              "iso_currency_code":null,"unofficial_currency_code":null,"name":"Refund","merchant_name":null,"pending":true}],
             "removed":[{"transaction_id":"t0"}],"accounts":[],"next_cursor":"c1","has_more":true,
             "transactions_update_status":"HISTORICAL_UPDATE_COMPLETE"}
            """);
        using SecretBytes access = Secret(Canary.Token);
        ChangePage page = await plaid.Client().GetChangesAsync(access, "c0", Stop);
        page.AddedOrModified.Should().HaveCount(2);
        page.AddedOrModified[0].Should().Be(new Core.Data.Transaction(
            "t1", "a1", new DateOnly(2026, 12, 1), 15.49m, "USD", "SYNTHETIC STREAM 123", "Synthetic Stream", "m1", "ENTERTAINMENT", false, "X"));
        page.AddedOrModified[1].Amount.Should().Be(-100m);
        page.AddedOrModified[1].Date.Should().Be(new DateOnly(2026, 12, 3));
        page.Removed.Should().Equal("t0");
        (page.NextCursor, page.HasMore, page.Ready).Should().Be(("c1", true, true));
        plaid.Sent.GetProperty("cursor").GetString().Should().Be("c0");
    }

    [Fact]
    public async Task AnEmptyCursorMeansNotReadyYet()
    {
        var plaid = new FakePlaid("""
            {"added":[],"modified":[],"removed":[],"accounts":[],"next_cursor":"","has_more":false,"transactions_update_status":"NOT_READY"}
            """);
        using SecretBytes access = Secret(Canary.Token);
        ChangePage page = await plaid.Client().GetChangesAsync(access, null, Stop);
        page.NextCursor.Should().BeNull();
        page.Ready.Should().BeFalse();
        plaid.Sent.TryGetProperty("cursor", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("\"HISTORICAL_UPDATE_COMPLETE\"", "c1", true)]
    // Seen in the sandbox: complete, but without a cursor or any transactions, which came a moment later.
    [InlineData("\"HISTORICAL_UPDATE_COMPLETE\"", "", false)]
    [InlineData("\"INITIAL_UPDATE_COMPLETE\"", "c1", false)]
    [InlineData("\"NOT_READY\"", "", false)]
    [InlineData("\"TRANSACTIONS_UPDATE_STATUS_UNKNOWN\"", "c1", false)]
    [InlineData("null", "c1", false)]
    public async Task ALoginIsReadyOnlyWhenPlaidSaysSoAndGivesACursor(string status, string cursor, bool ready)
    {
        var plaid = new FakePlaid($$"""
            {"added":[],"modified":[],"removed":[],"accounts":[],"next_cursor":"{{cursor}}","has_more":false,"transactions_update_status":{{status}} }
            """);
        using SecretBytes access = Secret(Canary.Token);
        (await plaid.Client().GetChangesAsync(access, null, Stop)).Ready.Should().Be(ready);
    }

    [Theory]
    [InlineData("ITEM_ERROR", "ITEM_LOGIN_REQUIRED", ProviderProblem.NeedsReconnect)]
    [InlineData("TRANSACTIONS_ERROR", "TRANSACTIONS_SYNC_MUTATION_DURING_PAGINATION", ProviderProblem.RestartSync)]
    [InlineData("INVALID_INPUT", "INVALID_API_KEYS", ProviderProblem.Refused)]
    [InlineData("INVALID_REQUEST", "SOMETHING_NEW", ProviderProblem.Refused)]
    [InlineData("API_ERROR", "INTERNAL_SERVER_ERROR", ProviderProblem.NoAnswer)]
    public async Task ErrorsAreSortedAndHoldNoCanary(string type, string code, ProviderProblem expected)
    {
        string leaks = JsonSerializer.Serialize(string.Join(" ", Canary.Leaks));
        var plaid = new FakePlaid($$"""{"error_type":"{{type}}","error_code":"{{code}}","error_message":{{leaks}}}""", HttpStatusCode.BadRequest);
        ProviderException error = await FailureAsync(plaid);
        error.Problem.Should().Be(expected);
        Canary.AssertAbsent(error + SafeError.Describe(error));
    }

    [Fact]
    public async Task AnErrorCodeThatIsNotACodeIsNotRepeated()
    {
        var plaid = new FakePlaid($$"""{"error_type":"X","error_code":"{{Canary.Token}}"}""", HttpStatusCode.BadRequest);
        Canary.AssertAbsent((await FailureAsync(plaid)).ToString());
    }

    [Theory]
    [InlineData("<html>not json</html>")]
    [InlineData("""{"access_token":5,"item_id":"x"}""")]
    [InlineData("")]
    public async Task NonsenseIsNoAnswer(string answer) =>
        (await FailureAsync(new FakePlaid(answer))).Problem.Should().Be(ProviderProblem.NoAnswer);

    [Fact]
    public async Task ANetworkErrorIsNoAnswerAndHoldsNoCanary()
    {
        var plaid = new FakePlaid("") { Throws = new HttpRequestException(string.Join(" ", Canary.Leaks)) };
        ProviderException error = await FailureAsync(plaid);
        error.Problem.Should().Be(ProviderProblem.NoAnswer);
        Canary.AssertAbsent(error.ToString());
    }

    [Fact]
    public async Task WithoutKeysNothingIsSent()
    {
        var plaid = new FakePlaid("{}");
        plaid.Secrets.Stored.Clear();
        await FluentActions.Awaiting(() => plaid.Client().StartLinkAsync(Stop)).Should().ThrowAsync<LeakFindrException>().WithMessage("*setup*");
        plaid.Url.Should().BeNull();
    }

    [Theory]
    [InlineData("https://secure.plaid.com/hl/x", true)]
    [InlineData("http://secure.plaid.com/hl/x", false)]
    [InlineData("https://plaid.com.example.invalid/", false)]
    [InlineData("https://notplaid.com.example.invalid/", false)]
    [InlineData("https://x" + "@secure.plaid.com/", false)]
    [InlineData("https://secure.plaid.com:8443/", false)]
    [InlineData("file:///c:/windows/system32/calc.exe", false)]
    public void OnlyPlaidsPagesAreOpened(string page, bool allowed) => SystemBrowser.IsPlaid(new Uri(page)).Should().Be(allowed);

    private static async Task<ProviderException> FailureAsync(FakePlaid plaid)
    {
        using SecretBytes publicToken = Secret(Canary.PublicToken);
        return (await FluentActions.Awaiting(() => plaid.Client().ExchangeAsync(publicToken, Stop)).Should().ThrowAsync<ProviderException>()).Which;
    }

    private static SecretBytes Secret(string value) => SecretBytes.TakeFrom(value.ToCharArray());

    private sealed class FakePlaid(string answer, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        private byte[] _sent = [];

        public MemorySecrets Secrets { get; } = new()
        {
            Stored = { [SecretNames.ClientId.Value] = Canary.ClientId, [SecretNames.ApiSecret.Value] = Canary.ApiSecret },
        };

        public Exception? Throws { get; init; }
        public string? Url { get; private set; }
        public JsonElement Sent => JsonSerializer.Deserialize<JsonElement>(_sent);

        public PlaidClient Client(bool live = false) => new(RunContext.Resolve(live, _ => null), Secrets, this);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri!.AbsoluteUri;
            // A secret in a header or the address could end up in a log somewhere along the way.
            Canary.AssertAbsent(request.RequestUri + request.Headers.ToString());
            _sent = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            return Throws is null ? new HttpResponseMessage(status) { Content = new StringContent(answer) } : throw Throws;
        }
    }
}

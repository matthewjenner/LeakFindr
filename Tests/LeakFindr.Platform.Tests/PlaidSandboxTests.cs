using System.Net.Http.Headers;
using System.Text.Json;
using LeakFindr.Core;
using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Secrets;
using LeakFindr.Core.Services;
using LeakFindr.Platform.Plaid;
using LeakFindr.Platform.Secrets;
using LeakFindr.Tests;

namespace LeakFindr.Platform.Tests;

/// <summary>
/// Against Plaid's real sandbox, which holds only made-up data. Skipped until sandbox keys are stored
/// (<c>leakfindr-cli setup</c>), so also in CI. Never live: the context here is always the sandbox one.
/// </summary>
public sealed class PlaidSandboxTests
{
    private static readonly WindowsCredentialStore Keys = new(RunContext.Sandbox);

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALinkPageIsOffered()
    {
        using PlaidClient plaid = ClientOrSkip();
        using LinkSession session = await plaid.StartLinkAsync(Stop);
        SystemBrowser.IsPlaid(session.Page).Should().BeTrue();
        (await plaid.CheckLinkAsync(session, Stop)).State.Should().Be(LinkState.Waiting);
    }

    [Fact]
    public async Task ALoginIsExchangedSyncedAndOfferedForReconnecting()
    {
        using PlaidClient plaid = ClientOrSkip();
        using SecretBytes publicToken = await SandboxLoginAsync();
        using NewAccess access = await plaid.ExchangeAsync(publicToken, Stop);

        ConnectionDetails details = await plaid.GetConnectionAsync(access.Token, Stop);
        details.Accounts.Should().NotBeEmpty();
        details.Accounts.Should().OnlyContain(a => a.LastFour.Length <= 4);

        List<Transaction> transactions = await AllTransactionsAsync(plaid, access.Token);
        transactions.Should().NotBeEmpty();
        transactions.Select(t => t.AccountId).Should().BeSubsetOf(details.Accounts.Select(a => a.Id));

        using LinkSession reconnect = await plaid.StartReconnectAsync(access.Token, Stop);
        SystemBrowser.IsPlaid(reconnect.Page).Should().BeTrue();

        // After removal the token is worthless, and removing again is recognized as already done.
        await plaid.RemoveAsync(access.Token, Stop);
        await FluentActions.Awaiting(() => plaid.GetConnectionAsync(access.Token, Stop)).Should().ThrowAsync<ProviderException>();
        (await FluentActions.Awaiting(() => plaid.RemoveAsync(access.Token, Stop)).Should().ThrowAsync<ProviderException>())
            .Which.Problem.Should().Be(ProviderProblem.AlreadyGone);
    }

    private static async Task<List<Transaction>> AllTransactionsAsync(PlaidClient plaid, SecretBytes access)
    {
        var all = new List<Transaction>();
        var answers = new List<string>();
        string? cursor = null;
        // Plaid needs a little while to prepare a new login's transactions.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            ChangePage page;
            do
            {
                page = await plaid.GetChangesAsync(access, cursor, Stop);
                all.AddRange(page.AddedOrModified);
                cursor = page.NextCursor;
                answers.Add($"{page.AddedOrModified.Count} changed, {page.Accounts.Count} accounts, ready: {page.Ready}, cursor: {cursor is not null}, more: {page.HasMore}");
            }
            while (page.HasMore);
            if (page.Ready)
                break;
            await Task.Delay(TimeSpan.FromSeconds(3), Stop);
        }
        all.Should().NotBeEmpty("Plaid answered: " + string.Join(" | ", answers));
        return all;
    }

    private static PlaidClient ClientOrSkip()
    {
        using SecretBytes? id = Keys.Read(SecretNames.ClientId);
        using SecretBytes? secret = Keys.Read(SecretNames.ApiSecret);
        Assert.SkipWhen(id is null || secret is null, "No Plaid sandbox keys are stored.");
        return new PlaidClient(RunContext.Sandbox, Keys);
    }

    /// <summary>Plaid's sandbox shortcut for signing in on its page. Test only: the app itself cannot call it.</summary>
    private static async Task<SecretBytes> SandboxLoginAsync()
    {
        using var body = new SensitiveBuffer();
        using (var json = new Utf8JsonWriter(body))
        {
            using SecretBytes id = Keys.Read(SecretNames.ClientId)!;
            using SecretBytes secret = Keys.Read(SecretNames.ApiSecret)!;
            json.WriteStartObject();
            json.WriteString("client_id", id.Span);
            json.WriteString("secret", secret.Span);
            // First Platypus Bank, and the test user whose accounts have recurring transactions.
            json.WriteString("institution_id", "ins_109508");
            json.WriteStartArray("initial_products");
            json.WriteStringValue("transactions");
            json.WriteEndArray();
            json.WriteStartObject("options");
            json.WriteString("override_username", "user_transactions_dynamic");
            json.WriteString("override_password", "synthetic");
            json.WriteEndObject();
            json.WriteEndObject();
        }
        using var http = new HttpClient();
        using var content = new ReadOnlyMemoryContent(body.Written);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using HttpResponseMessage response = await http.PostAsync("https://sandbox.plaid.com/sandbox/public_token/create", content, Stop);
        response.IsSuccessStatusCode.Should().BeTrue();
        using JsonDocument answer = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Stop));
        return SecretBytes.TakeFrom(answer.RootElement.GetProperty("public_token").GetString()!.ToCharArray());
    }
}

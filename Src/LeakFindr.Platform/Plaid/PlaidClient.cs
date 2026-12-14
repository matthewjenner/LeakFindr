using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using LeakFindr.Core;
using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Secrets;
using LeakFindr.Core.Services;

namespace LeakFindr.Platform.Plaid;

/// <summary>
/// Plaid, read-only. Linking uses Plaid's Hosted Link: the person signs in on Plaid's own page and this client asks
/// Plaid how it went, so the app never listens on the network.
/// </summary>
/// <remarks>
/// Secrets go into request bodies as bytes and come out of responses as bytes, so none of them becomes a string.
/// Only the endpoints below are ever called (ArchitectureTests).
/// </remarks>
public sealed class PlaidClient : ITransactionProvider, IDisposable
{
    private const string LinkCreate = "/link/token/create";
    private const string LinkGet = "/link/token/get";
    private const string Exchange = "/item/public_token/exchange";
    private const string ItemRemove = "/item/remove";
    private const string AccountsGet = "/accounts/get";
    private const string TransactionsSync = "/transactions/sync";

    private const string ApiVersion = "2020-09-14";

    /// <summary>
    /// The most Plaid offers. It is fixed when a login is linked: asking for less would mean linking again for more,
    /// and using up another of the trial's ten connections.
    /// </summary>
    internal const int DaysOfHistory = 730;

    private const int PageSize = 500;

    private readonly ISecretStore _secrets;
    private readonly HttpClient _http;

    public PlaidClient(RunContext context, ISecretStore secrets)
        : this(context, secrets, new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
    }

    /// <summary>For tests: a handler that answers instead of Plaid.</summary>
    internal PlaidClient(RunContext context, ISecretStore secrets, HttpMessageHandler handler)
    {
        _secrets = secrets;
        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri(context.Mode == RunMode.Live ? "https://production.plaid.com" : "https://sandbox.plaid.com"),
            Timeout = TimeSpan.FromSeconds(60),
        };
        _http.DefaultRequestHeaders.Add("Plaid-Version", ApiVersion);
    }

    public Task<LinkSession> StartLinkAsync(CancellationToken stop) => CreateLinkAsync(null, stop);

    public Task<LinkSession> StartReconnectAsync(SecretBytes access, CancellationToken stop) => CreateLinkAsync(access, stop);

    public Task<LinkProgress> CheckLinkAsync(LinkSession session, CancellationToken stop) =>
        PostAsync(LinkGet, json => json.WriteString("link_token", session.Token.Span), ReadProgress, stop);

    public Task<NewAccess> ExchangeAsync(SecretBytes publicToken, CancellationToken stop) =>
        PostAsync(
            Exchange,
            json => json.WriteString("public_token", publicToken.Span),
            root => new NewAccess(Text(root, "item_id"), Secret(root, "access_token")),
            stop);

    public Task<ConnectionDetails> GetConnectionAsync(SecretBytes access, CancellationToken stop) =>
        PostAsync(
            AccountsGet,
            json => json.WriteString("access_token", access.Span),
            root =>
            {
                JsonElement item = root.GetProperty("item");
                return new ConnectionDetails(
                    OptionalText(item, "institution_id") ?? "unknown", OptionalText(item, "institution_name"), ReadAccounts(root));
            },
            stop);

    public Task<ChangePage> GetChangesAsync(SecretBytes access, string? cursor, CancellationToken stop) =>
        PostAsync(
            TransactionsSync,
            json =>
            {
                json.WriteString("access_token", access.Span);
                if (cursor is not null)
                    json.WriteString("cursor", cursor);
                json.WriteNumber("count", PageSize);
            },
            ReadChanges,
            stop);

    public Task RemoveAsync(SecretBytes access, CancellationToken stop) =>
        PostAsync(ItemRemove, json => json.WriteString("access_token", access.Span), _ => true, stop);

    public void Dispose() => _http.Dispose();

    private Task<LinkSession> CreateLinkAsync(SecretBytes? reconnect, CancellationToken stop) =>
        PostAsync(
            LinkCreate,
            json =>
            {
                json.WriteString("client_name", "LeakFindr");
                json.WriteString("language", "en");
                json.WriteStartArray("country_codes");
                json.WriteStringValue("US");
                json.WriteEndArray();
                json.WriteStartObject("user");
                // Plaid asks for an id that is not personal. There is only one user.
                json.WriteString("client_user_id", "local-user");
                json.WriteEndObject();
                json.WriteStartObject("hosted_link");
                json.WriteEndObject();
                if (reconnect is not null)
                {
                    // Update mode: the same connection and token, so nothing is used up. It takes no products.
                    json.WriteString("access_token", reconnect.Span);
                    return;
                }
                json.WriteStartArray("products");
                json.WriteStringValue("transactions");
                json.WriteEndArray();
                json.WriteStartObject("transactions");
                json.WriteNumber("days_requested", DaysOfHistory);
                json.WriteEndObject();
            },
            root => new LinkSession(Secret(root, "link_token"), new Uri(Text(root, "hosted_link_url"))),
            stop);

    private async Task<T> PostAsync<T>(string path, Action<Utf8JsonWriter> write, Func<JsonElement, T> read, CancellationToken stop)
    {
        using var request = new SensitiveBuffer();
        using (var json = new Utf8JsonWriter(request))
        {
            json.WriteStartObject();
            using (SecretBytes clientId = Key(SecretNames.ClientId))
                json.WriteString("client_id", clientId.Span);
            using (SecretBytes secret = Key(SecretNames.ApiSecret))
                json.WriteString("secret", secret.Span);
            write(json);
            json.WriteEndObject();
        }

        using var answer = new SensitiveBuffer();
        bool ok;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ReadOnlyMemoryContent(request.Written) };
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using HttpResponseMessage response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, stop);
            ok = response.IsSuccessStatusCode;
            await answer.ReadFromAsync(await response.Content.ReadAsStreamAsync(stop), stop);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException
            || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            // The original is dropped on purpose: only its kind is passed on.
            throw new ProviderException(ProviderProblem.NoAnswer, $"Plaid did not answer ({e.GetType().Name}).");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(answer.Written);
            return ok ? read(document.RootElement) : throw Refusal(document.RootElement);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // These errors can quote what they were reading.
            throw new ProviderException(ProviderProblem.NoAnswer, "Plaid sent an answer LeakFindr does not understand.");
        }
    }

    private SecretBytes Key(SecretName name) =>
        _secrets.Read(name) ?? throw new LeakFindrException("LeakFindr has no Plaid keys yet. Run setup first.");

    /// <summary>Only Plaid's error code is passed on: its longer messages can repeat what was sent.</summary>
    private static ProviderException Refusal(JsonElement root)
    {
        string code = OptionalText(root, "error_code") ?? "UNKNOWN";
        if (code.Length > 80 || !code.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_'))
            code = "UNKNOWN";
        // Trouble on Plaid's side: whether the request took effect is not certain.
        if (OptionalText(root, "error_type") == "API_ERROR" || code == "UNKNOWN")
            return new ProviderException(ProviderProblem.NoAnswer, $"Plaid had a problem ({code}). Try again later.");
        return code switch
        {
            "ITEM_LOGIN_REQUIRED" or "PENDING_EXPIRATION" or "PENDING_DISCONNECT" =>
                new ProviderException(ProviderProblem.NeedsReconnect, "The bank wants you to sign in again."),
            "TRANSACTIONS_SYNC_MUTATION_DURING_PAGINATION" =>
                new ProviderException(ProviderProblem.RestartSync, "The transactions changed while they were being read."),
            "ITEM_NOT_FOUND" =>
                new ProviderException(ProviderProblem.AlreadyGone, "Plaid no longer knows this connection."),
            "INVALID_API_KEYS" =>
                new ProviderException(ProviderProblem.Refused, "Plaid does not accept these keys. The sandbox and live each have their own secret."),
            _ => new ProviderException(ProviderProblem.Refused, $"Plaid refused the request ({code})."),
        };
    }

    private static LinkProgress ReadProgress(JsonElement root)
    {
        if (!root.TryGetProperty("link_sessions", out JsonElement sessions) || sessions.ValueKind != JsonValueKind.Array)
            return new LinkProgress(LinkState.Waiting);

        // The page can be opened more than once: as long as one visit is still going on, nothing is decided.
        bool open = false;
        bool abandoned = false;
        bool finished = false;
        foreach (JsonElement session in sessions.EnumerateArray())
        {
            if (Object(session, "results") is { } results
                && results.TryGetProperty("item_add_results", out JsonElement added)
                && added.ValueKind == JsonValueKind.Array
                && added.GetArrayLength() > 0)
                return new LinkProgress(LinkState.Finished, ReadLogin(added[0]));
            if (OptionalText(session, "finished_at") is null)
                open = true;
            else if (Object(session, "exit") is null)
                finished = true;
            else
                abandoned = true;
        }
        return new LinkProgress(finished ? LinkState.Finished : abandoned && !open ? LinkState.Abandoned : LinkState.Waiting);
    }

    private static LinkedLogin ReadLogin(JsonElement added)
    {
        JsonElement? institution = Object(added, "institution");
        return new LinkedLogin(
            Secret(added, "public_token"),
            (institution is { } i ? OptionalText(i, "institution_id") : null) ?? "unknown",
            (institution is { } n ? OptionalText(n, "name") : null) ?? "Unknown institution",
            ReadAccounts(added));
    }

    private static List<ProviderAccount> ReadAccounts(JsonElement parent)
    {
        var accounts = new List<ProviderAccount>();
        if (!parent.TryGetProperty("accounts", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            return accounts;
        foreach (JsonElement account in list.EnumerateArray())
        {
            // Link calls it "id", the rest of the API "account_id".
            string id = OptionalText(account, "account_id") ?? Text(account, "id");
            string mask = OptionalText(account, "mask") ?? "";
            accounts.Add(new ProviderAccount(
                id,
                OptionalText(account, "name") ?? "Account",
                OptionalText(account, "subtype") ?? OptionalText(account, "type") ?? "account",
                mask[^Math.Min(4, mask.Length)..]));
        }
        return accounts;
    }

    private static ChangePage ReadChanges(JsonElement root)
    {
        var changed = new List<Transaction>();
        foreach (string list in new[] { "added", "modified" })
            foreach (JsonElement transaction in root.GetProperty(list).EnumerateArray())
                changed.Add(ReadTransaction(transaction));
        string? cursor = OptionalText(root, "next_cursor");
        return new ChangePage(
            changed,
            [.. root.GetProperty("removed").EnumerateArray().Select(r => Text(r, "transaction_id"))],
            ReadAccounts(root),
            // Empty while Plaid is still preparing the first transactions: the same as no cursor.
            string.IsNullOrEmpty(cursor) ? null : cursor,
            root.GetProperty("has_more").GetBoolean(),
            // Plaid can say "complete" a moment before it hands out the first transactions. It gives no cursor then.
            OptionalText(root, "transactions_update_status") == "HISTORICAL_UPDATE_COMPLETE" && !string.IsNullOrEmpty(cursor));
    }

    private static Transaction ReadTransaction(JsonElement t) => new(
        Text(t, "transaction_id"),
        Text(t, "account_id"),
        DateOnly.ParseExact(OptionalText(t, "authorized_date") ?? Text(t, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        t.GetProperty("amount").GetDecimal(),
        OptionalText(t, "iso_currency_code") ?? OptionalText(t, "unofficial_currency_code") ?? "USD",
        OptionalText(t, "name") ?? OptionalText(t, "merchant_name") ?? "",
        OptionalText(t, "merchant_name"),
        OptionalText(t, "merchant_entity_id"),
        Object(t, "personal_finance_category") is { } category ? OptionalText(category, "primary") : null,
        t.GetProperty("pending").GetBoolean(),
        Object(t, "personal_finance_category") is { } detail ? OptionalText(detail, "detailed") : null);

    private static string Text(JsonElement parent, string name) => OptionalText(parent, name) ?? throw new KeyNotFoundException();

    private static string? OptionalText(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement? Object(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Object ? value : null;

    /// <summary>Copies a secret out of the answer without making a string of it.</summary>
    private static SecretBytes Secret(JsonElement parent, string name)
    {
        JsonElement value = parent.GetProperty(name);
        if (value.ValueKind != JsonValueKind.String)
            throw new KeyNotFoundException();
        // As written, in its quotes. Plaid's tokens need no escaping, so an escaped one is not a token.
        ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(value)[1..^1];
        if (raw.IsEmpty || raw.Contains((byte)'\\'))
            throw new FormatException();
        return SecretBytes.CopyFrom(raw);
    }
}

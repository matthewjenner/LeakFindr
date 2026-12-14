using LeakFindr.Core.Providers;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Services;

/// <summary>What the app's secrets are called in the credential store.</summary>
public static class SecretNames
{
    private const string AccessPrefix = "plaid/item/";

    public static SecretName ClientId { get; } = new("plaid/client-id");

    public static SecretName ApiSecret { get; } = new("plaid/secret");

    public static SecretName DataKey { get; } = new("data-key");

    public static SecretName Access(string connectionId) => new(AccessPrefix + connectionId);

    /// <summary>The connection an access token belongs to, or null if the name is another kind of secret.</summary>
    public static string? ConnectionOf(SecretName name) =>
        name.Value.StartsWith(AccessPrefix, StringComparison.OrdinalIgnoreCase) ? name.Value[AccessPrefix.Length..] : null;
}

/// <summary>Takes the provider's API keys once and checks that they work.</summary>
public sealed class SetupService(ISecretStore secrets, ITransactionProvider provider)
{
    /// <summary>Stores both keys. Whatever was typed is zeroed, also when this throws.</summary>
    public void Save(Span<char> clientId, Span<char> apiSecret)
    {
        try
        {
            Span<char> id = clientId.Trim();
            Span<char> secret = apiSecret.Trim();
            // Checked before anything is stored, so that one bad paste does not leave half a pair behind.
            if (!LooksLikeKey(id) || !LooksLikeKey(secret))
                throw new LeakFindrException("A Plaid client ID and secret are letters and digits only. Copy them again from the dashboard.");
            var entry = new SecretEntry(secrets);
            entry.Save(SecretNames.ClientId, id);
            entry.Save(SecretNames.ApiSecret, secret);
        }
        finally
        {
            clientId.Clear();
            apiSecret.Clear();
        }
    }

    /// <summary>Asks Plaid for a link page and drops it again. Uses up nothing.</summary>
    public async Task VerifyAsync(CancellationToken stop)
    {
        using LinkSession session = await provider.StartLinkAsync(stop);
    }

    private static bool LooksLikeKey(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
            if (!char.IsAsciiLetterOrDigit(c))
                return false;
        return text.Length is >= 16 and <= 100;
    }
}

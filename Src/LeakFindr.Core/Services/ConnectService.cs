using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Services;

/// <summary>
/// Links bank logins without wasting any of the trial's ten connections. A connection is used up only by
/// <see cref="KeepAsync"/>, after the person has seen what was linked; a login that is already connected is refused.
/// </summary>
public sealed class ConnectService(
    ITransactionProvider provider,
    ISecretStore secrets,
    IDataStore data,
    TrialBudget budget,
    IBrowser browser,
    TimeProvider time)
{
    private static readonly SecretName Probe = new("write-check");

    /// <summary>How often the provider is asked whether the person has finished.</summary>
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(3);

    /// <summary>The provider's page expires after 30 minutes.</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(30);

    /// <summary>Opens the provider's page and waits. Null if the person closed it. Uses up nothing yet.</summary>
    public async Task<PendingConnection?> LinkAsync(CancellationToken stop)
    {
        budget.EnsureOneLeft();
        using LinkSession session = await provider.StartLinkAsync(stop);
        LinkProgress progress = await WaitAsync(session, stop);
        if (progress.State == LinkState.Abandoned)
            return null;
        LinkedLogin login = progress.Login
            ?? throw new ProviderException(ProviderProblem.NoAnswer, "Plaid says linking finished but did not say what was linked. Nothing was used up.");
        bool duplicate = data.Load().Connections.Any(c => c.InstitutionId == login.InstitutionId);
        return new PendingConnection(login, duplicate);
    }

    /// <summary>Keeps a linked login. In live mode this uses up one of the trial's connections, for good.</summary>
    /// <param name="secondLogin">The institution is already connected, and this is a different login there.</param>
    public async Task KeepAsync(PendingConnection pending, bool secondLogin, CancellationToken stop)
    {
        if (pending.AlreadyConnected && !secondLogin)
            throw new LeakFindrException($"{pending.Institution} is already connected. Nothing was used up. To fix a connection, reconnect it.");

        // Everything that can fail is tried first: once the exchange is made, a token that cannot be stored is a wasted connection.
        AppData before = data.Load();
        data.Save(before);
        CheckSecretsCanBeWritten();
        stop.ThrowIfCancellationRequested();

        budget.Take();
        NewAccess access;
        try
        {
            // Not stoppable from here on: the answer holds the only copy of the token.
            access = await provider.ExchangeAsync(pending.Login.PublicToken, CancellationToken.None);
        }
        catch (ProviderException e) when (e.Problem != ProviderProblem.NoAnswer)
        {
            budget.GiveBack();
            throw;
        }
        catch (ProviderException e)
        {
            throw new LeakFindrException(
                e.Message + " The connection may or may not have been made, so it is counted as used. Compare the count with Plaid's dashboard.");
        }
        using (access)
        {
            secrets.Write(SecretNames.Access(access.ConnectionId), access.Token);
            var connection = new Connection(access.ConnectionId, pending.Login.InstitutionId, pending.Login.InstitutionName, time.GetUtcNow());
            data.Save(before.WithConnection(connection).WithAccounts(connection.Id, pending.Login.Accounts));
        }
    }

    /// <summary>Renews a connection the bank has expired. Never uses up a new one. False if the person closed the page.</summary>
    public async Task<bool> ReconnectAsync(string connectionId, CancellationToken stop)
    {
        Connection connection = data.Load().Connections.SingleOrDefault(c => c.Id == connectionId)
            ?? throw new LeakFindrException("That connection is not on file.");
        LinkSession session;
        using (SecretBytes access = secrets.Read(SecretNames.Access(connectionId))
            ?? throw new LeakFindrException($"The access token for {connection.InstitutionName} is missing from the credential store."))
            session = await provider.StartReconnectAsync(access, stop);
        using (session)
        {
            LinkProgress progress = await WaitAsync(session, stop);
            progress.Login?.Dispose();
            if (progress.State == LinkState.Abandoned)
                return false;
        }
        data.Save(data.Load().WithConnection(connection with { NeedsReconnect = false }));
        return true;
    }

    private async Task<LinkProgress> WaitAsync(LinkSession session, CancellationToken stop)
    {
        browser.Open(session.Page);
        long started = time.GetTimestamp();
        while (time.GetElapsedTime(started) < GiveUpAfter)
        {
            await Task.Delay(PollEvery, time, stop);
            LinkProgress progress;
            try
            {
                progress = await provider.CheckLinkAsync(session, stop);
            }
            catch (ProviderException e) when (e.Problem == ProviderProblem.NoAnswer)
            {
                // A hiccup while someone is signing in to their bank must not throw that away.
                continue;
            }
            if (progress.State != LinkState.Waiting)
                return progress;
        }
        throw new LeakFindrException("The Plaid page expired before linking was finished. Nothing was used up.");
    }

    private void CheckSecretsCanBeWritten()
    {
        using SecretBytes nothing = SecretBytes.Random(16);
        secrets.Write(Probe, nothing);
        secrets.Delete(Probe);
    }
}

/// <summary>A login the person linked and has yet to confirm, in a form that can be shown.</summary>
public sealed class PendingConnection : IDisposable
{
    internal PendingConnection(LinkedLogin login, bool alreadyConnected)
    {
        Login = login;
        AlreadyConnected = alreadyConnected;
        Institution = Redactor.Redact(login.InstitutionName);
        Accounts = [.. login.Accounts.Select(a => AccountView.From(a, login.InstitutionName))];
    }

    internal LinkedLogin Login { get; }

    public string Institution { get; }

    public bool AlreadyConnected { get; }

    public IReadOnlyList<AccountView> Accounts { get; }

    public void Dispose() => Login.Dispose();
}

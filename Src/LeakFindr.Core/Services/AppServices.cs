using LeakFindr.Core.Data;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Secrets;

namespace LeakFindr.Core.Services;

/// <summary>Everything a front end may call, for sandbox or live. Platform's <c>AppServicesFactory</c> builds the real one.</summary>
public sealed class AppServices
{
    public AppServices(
        RunContext context,
        ITransactionProvider provider,
        ISecretStore secrets,
        IDataStore data,
        IConnectionCounter counter,
        IBrowser browser,
        TimeProvider time)
    {
        Mode = context.Mode;
        Budget = new TrialBudget(context, counter, data);
        Setup = new SetupService(secrets, provider);
        Connect = new ConnectService(provider, secrets, data, Budget, browser, time);
        Accounts = new AccountsService(data);
        Sync = new SyncService(provider, secrets, data, time);
    }

    public RunMode Mode { get; }

    public TrialBudget Budget { get; }

    public SetupService Setup { get; }

    public ConnectService Connect { get; }

    public AccountsService Accounts { get; }

    public SyncService Sync { get; }
}

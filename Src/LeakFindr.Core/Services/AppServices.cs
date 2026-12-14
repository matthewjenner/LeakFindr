using LeakFindr.Core.Data;
using LeakFindr.Core.Files;
using LeakFindr.Core.Providers;
using LeakFindr.Core.Reports;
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
        IUserFiles files,
        TimeProvider time)
    {
        Mode = context.Mode;
        Budget = new TrialBudget(context, counter, data);
        Setup = new SetupService(secrets, provider);
        Connect = new ConnectService(provider, secrets, data, Budget, browser, time);
        Accounts = new AccountsService(data);
        Sync = new SyncService(provider, secrets, data, time);
        Reports = new ReportService(data, time);
        Import = new ImportService(data, files);
        Export = new ExportService(data, files, time);
        Removal = new RemovalService(provider, secrets, data, Budget);
    }

    public RunMode Mode { get; }

    public TrialBudget Budget { get; }

    public SetupService Setup { get; }

    public ConnectService Connect { get; }

    public AccountsService Accounts { get; }

    public SyncService Sync { get; }

    public ReportService Reports { get; }

    public ImportService Import { get; }

    public ExportService Export { get; }

    public RemovalService Removal { get; }
}

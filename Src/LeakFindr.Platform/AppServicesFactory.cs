using LeakFindr.Core;
using LeakFindr.Core.Services;
using LeakFindr.Platform.Data;
using LeakFindr.Platform.Plaid;
using LeakFindr.Platform.Secrets;

namespace LeakFindr.Platform;

/// <summary>Puts the real services together. Both front ends start here.</summary>
public static class AppServicesFactory
{
    /// <exception cref="LiveModeBlockedException">Live was asked for in a Claude Code session.</exception>
    public static AppServices Open(bool live)
    {
        RunContext context = RunContexts.Resolve(live);
        var secrets = new WindowsCredentialStore(context);
        var folder = new DataFolder(context);
        return new AppServices(
            context,
            new PlaidClient(context, secrets),
            secrets,
            new EncryptedDataStore(context, folder, secrets),
            new FileConnectionCounter(folder),
            new SystemBrowser(),
            new UserFiles(),
            TimeProvider.System);
    }
}

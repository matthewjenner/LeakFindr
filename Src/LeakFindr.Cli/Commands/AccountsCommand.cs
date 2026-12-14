using LeakFindr.Core.Services;
using Spectre.Console;

namespace LeakFindr.Cli.Commands;

internal sealed class AccountsCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<LiveSettings>(console, open)
{
    protected override Task<int> RunAsync(AppServices services, LiveSettings settings, CancellationToken stop)
    {
        ShowAccounts(services.Accounts.List());
        return Task.FromResult(0);
    }
}

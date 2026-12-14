using System.ComponentModel;
using LeakFindr.Core;
using LeakFindr.Core.Services;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli.Commands;

/// <summary>Sandbox unless <c>--live</c> is given.</summary>
internal class LiveSettings : CommandSettings
{
    [CommandOption("--live")]
    [Description("Use your real accounts instead of Plaid's sandbox.")]
    public bool Live { get; init; }
}

/// <summary>A command that works on the sandbox or live services, and says which.</summary>
internal abstract class ServiceCommand<TSettings>(IAnsiConsole console, OpenServices open) : AsyncCommand<TSettings>
    where TSettings : LiveSettings
{
    protected IAnsiConsole Output { get; } = console;

    public sealed override Task<int> ExecuteAsync(CommandContext context, TSettings settings, CancellationToken cancellationToken)
    {
        AppServices services = open(settings.Live);
        Output.MarkupLine(services.Mode == RunMode.Live ? "[yellow]LIVE: your real accounts[/]" : "[grey]Sandbox: made-up data (add --live for real accounts)[/]");
        return RunAsync(services, settings, cancellationToken);
    }

    protected abstract Task<int> RunAsync(AppServices services, TSettings settings, CancellationToken stop);

    protected void ShowBudget(TrialBudget budget)
    {
        if (budget.Applies)
            Output.WriteLine($"Trial connections: {budget.Used} of {TrialBudget.Limit} used, {budget.Remaining} left. Disconnecting never gives one back.");
    }

    protected void ShowAccounts(IReadOnlyList<AccountView> accounts)
    {
        Table table = new Table().AddColumns("Institution", "Account", "Type", "Number");
        foreach (AccountView account in accounts)
            table.AddRow(new Text(account.Institution), new Text(account.Name), new Text(account.Type), new Text(account.LastFour));
        Output.Write(table);
    }
}

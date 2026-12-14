using System.ComponentModel;
using LeakFindr.Core.Services;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli.Commands;

internal sealed class ConnectCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<ConnectCommand.Settings>(console, open)
{
    internal sealed class Settings : LiveSettings
    {
        [CommandOption("--second-login")]
        [Description("Allow another login at an institution that is already connected.")]
        public bool SecondLogin { get; init; }
    }

    protected override async Task<int> RunAsync(AppServices services, Settings settings, CancellationToken stop)
    {
        ShowBudget(services.Budget);
        services.Budget.EnsureOneLeft();
        Output.WriteLine("Your browser opens Plaid's page, where you sign in to the bank. Select every account you want:");
        Output.WriteLine("all accounts under one login count as one connection.");

        using PendingConnection? pending = await Output.Status()
            .StartAsync("Waiting for you to finish in the browser (Ctrl+C to stop)...", _ => services.Connect.LinkAsync(stop));
        if (pending is null)
        {
            Output.WriteLine("The page was closed before finishing. Nothing was used up.");
            return 1;
        }

        ShowAccounts(pending.Accounts);
        if (services.Budget.Applies && !(pending.AlreadyConnected && !settings.SecondLogin))
        {
            string question = $"Keep {pending.Institution}? This uses 1 of your {services.Budget.Remaining} remaining trial connections, for good.";
            if (!await Output.PromptAsync(new ConfirmationPrompt(Markup.Escape(question)) { DefaultValue = false }, stop))
            {
                Output.WriteLine("Not kept.");
                return 1;
            }
        }
        await services.Connect.KeepAsync(pending, settings.SecondLogin, stop);
        Output.WriteLine($"Connected {pending.Institution}. Run sync to fetch its transactions.");
        ShowBudget(services.Budget);
        return 0;
    }
}

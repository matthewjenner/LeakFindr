using LeakFindr.Core.Services;
using Spectre.Console;

namespace LeakFindr.Cli.Commands;

internal sealed class DisconnectCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<LiveSettings>(console, open)
{
    protected override async Task<int> RunAsync(AppServices services, LiveSettings settings, CancellationToken stop)
    {
        IReadOnlyList<RemovableView> choices = services.Accounts.Removable();
        if (choices.Count == 0)
        {
            Output.WriteLine("There is nothing to disconnect.");
            return 1;
        }
        RemovableView chosen = await Output.PromptAsync(
            new SelectionPrompt<RemovableView>()
                .Title("Which one?")
                .UseConverter(c => Markup.Escape(c.Name + (c.Imported ? " (imported)" : "")))
                .AddChoices(choices),
            stop);
        if (!chosen.Imported && services.Budget.Applies)
            Output.MarkupLine("[yellow]This does not give a trial connection back: connecting again would use another. If the bank only wants you to sign in again, use reconnect.[/]");
        string question = $"Remove {chosen.Name} and its transactions from this computer" + (chosen.Imported ? "?" : ", and end Plaid's access?");
        if (!await Output.PromptAsync(new ConfirmationPrompt(Markup.Escape(question)) { DefaultValue = false }, stop))
        {
            Output.WriteLine("Nothing was removed.");
            return 1;
        }
        RemovalText.Show(Output, await services.Removal.DisconnectAsync(chosen.Id, stop));
        ShowBudget(services.Budget);
        return 0;
    }
}

internal sealed class WipeCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<LiveSettings>(console, open)
{
    private const string Word = "wipe";

    protected override async Task<int> RunAsync(AppServices services, LiveSettings settings, CancellationToken stop)
    {
        Output.WriteLine("This ends Plaid's access to every connection, then deletes all transactions and all stored keys.");
        if (services.Budget.Applies)
            Output.MarkupLine("[yellow]Trial connections are not given back: connecting the same banks again would use new ones.[/]");
        string typed = await Output.PromptAsync(new TextPrompt<string>($"Type {Word} to go ahead:").AllowEmpty(), stop);
        if (typed.Trim() != Word)
        {
            Output.WriteLine("Nothing was removed.");
            return 1;
        }

        WipeResult result = await services.Removal.WipeAsync(stop);
        foreach (Removed removed in result.Removed)
            RemovalText.Show(Output, removed);
        if (result.Complete)
        {
            Output.WriteLine($"Deleted the data file and {result.SecretsDeleted} stored keys. Run setup to start again.");
            if (services.Budget.Applies)
                Output.WriteLine("Only the count of used trial connections was kept.");
            return 0;
        }
        Output.WriteLine("These could not be ended at Plaid, so they and the keys were kept. Run wipe again:");
        foreach (string problem in result.NotRevoked)
            Output.WriteLine("  " + problem);
        return 1;
    }
}

internal static class RemovalText
{
    public static void Show(IAnsiConsole output, Removed removed)
    {
        string access = removed.Revocation switch
        {
            Revocation.Revoked => " Plaid's access has ended.",
            Revocation.TokenMissing => " Its access token was missing, so Plaid could NOT be told: end its access in Plaid's dashboard or at the bank.",
            _ => "",
        };
        output.WriteLine($"Removed {removed.Name}: {removed.Accounts} accounts and {removed.Transactions} transactions.{access}");
    }
}

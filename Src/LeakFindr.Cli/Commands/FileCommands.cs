using System.ComponentModel;
using LeakFindr.Core.Files;
using LeakFindr.Core.Services;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli.Commands;

internal sealed class ImportCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<ImportCommand.Settings>(console, open)
{
    internal sealed class Settings : LiveSettings
    {
        [CommandArgument(0, "<file>")]
        [Description("The CSV file exported from the card.")]
        public string Path { get; init; } = "";

        [CommandOption("--account <NAME>")]
        [Description("What to call the account (Apple Card unless given). Use the same name every time.")]
        [DefaultValue(ImportService.DefaultAccount)]
        public string Account { get; init; } = ImportService.DefaultAccount;
    }

    protected override Task<int> RunAsync(AppServices services, Settings settings, CancellationToken stop)
    {
        ImportResult result = services.Import.Import(settings.Path, settings.Account);
        Output.WriteLine($"{result.Account}: {result.Added} transactions added, {result.AlreadyThere} were already there. No Plaid connection was used.");
        Output.WriteLine("The CSV file itself is not encrypted. Delete it if you no longer need it.");
        return Task.FromResult(0);
    }
}

internal sealed class ExportCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<ExportCommand.Settings>(console, open)
{
    internal sealed class Settings : PeriodSettings
    {
        [CommandArgument(0, "<file>")]
        [Description("The new .csv file to write, outside any git repository.")]
        public string Path { get; init; } = "";
    }

    protected override async Task<int> RunAsync(AppServices services, Settings settings, CancellationToken stop)
    {
        Output.MarkupLine("[yellow]" + Markup.Escape(ExportService.Warning) + "[/]");
        bool accepted = await Output.PromptAsync(new ConfirmationPrompt("Export anyway?") { DefaultValue = false }, stop);
        ExportResult result = services.Export.Export(settings.Path, settings.Days, accepted);
        Output.WriteLine("Exported to " + result.Path);
        return 0;
    }
}

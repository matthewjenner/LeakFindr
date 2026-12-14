using System.ComponentModel;
using System.Globalization;
using LeakFindr.Core.Services;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli.Commands;

internal sealed class ConnectionsCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<ConnectionsCommand.Settings>(console, open)
{
    internal sealed class Settings : LiveSettings
    {
        [CommandOption("--used <NUMBER>")]
        [Description("Correct the number of used trial connections to what Plaid's dashboard shows.")]
        public int? Used { get; init; }
    }

    protected override Task<int> RunAsync(AppServices services, Settings settings, CancellationToken stop)
    {
        if (settings.Used is { } used)
            services.Budget.Correct(used);

        Table table = new Table().AddColumns("Institution", "Accounts", "Connected", "State");
        foreach (ConnectionView connection in services.Accounts.Connections())
            table.AddRow(
                new Text(connection.Institution),
                new Text(connection.Accounts.ToString(CultureInfo.InvariantCulture)),
                new Text(connection.ConnectedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new Text(connection.NeedsReconnect ? "Sign in again: reconnect" : "OK"));
        Output.Write(table);
        ShowBudget(services.Budget);
        return Task.FromResult(0);
    }
}

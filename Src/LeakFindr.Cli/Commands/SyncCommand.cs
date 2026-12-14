using System.Globalization;
using LeakFindr.Core.Services;
using Spectre.Console;

namespace LeakFindr.Cli.Commands;

internal sealed class SyncCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<LiveSettings>(console, open)
{
    protected override async Task<int> RunAsync(AppServices services, LiveSettings settings, CancellationToken stop)
    {
        IReadOnlyList<SyncResult> results = await Output.Status().StartAsync("Fetching transactions...", _ => services.Sync.SyncAsync(stop));
        if (results.Count == 0)
        {
            Output.WriteLine("There are no connections yet. Run connect first.");
            return 1;
        }
        Table table = new Table().AddColumns("Institution", "New or changed", "Removed", "Result");
        foreach (SyncResult result in results)
            table.AddRow(
                new Text(result.Institution),
                new Text(result.Changed.ToString(CultureInfo.InvariantCulture)),
                new Text(result.Removed.ToString(CultureInfo.InvariantCulture)),
                new Text(Describe(result)));
        Output.Write(table);
        return results.All(r => r.State is SyncState.Done or SyncState.StillPreparing) ? 0 : 1;
    }

    private static string Describe(SyncResult result) => result.State switch
    {
        SyncState.Done => "Up to date",
        SyncState.StillPreparing => "Plaid is still collecting older transactions: sync again in a few minutes",
        SyncState.NeedsReconnect => "The bank wants you to sign in again: run reconnect",
        _ => result.Problem ?? "Failed",
    };
}

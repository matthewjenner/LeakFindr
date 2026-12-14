using LeakFindr.Core.Services;
using Spectre.Console;

namespace LeakFindr.Cli.Commands;

internal sealed class ReconnectCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<LiveSettings>(console, open)
{
    protected override async Task<int> RunAsync(AppServices services, LiveSettings settings, CancellationToken stop)
    {
        IReadOnlyList<ConnectionView> connections = services.Accounts.Connections();
        if (connections.Count == 0)
        {
            Output.WriteLine("There are no connections yet. Run connect first.");
            return 1;
        }
        ConnectionView chosen = await Output.PromptAsync(
            new SelectionPrompt<ConnectionView>()
                .Title("Which one?")
                .UseConverter(c => Markup.Escape(c.Institution + (c.NeedsReconnect ? " (needs you to sign in)" : "")))
                .AddChoices(connections),
            stop);
        bool done = await Output.Status()
            .StartAsync("Waiting for you to finish in the browser (Ctrl+C to stop)...", _ => services.Connect.ReconnectAsync(chosen.Id, stop));
        Output.WriteLine(done ? $"Reconnected {chosen.Institution}. No new connection was used." : "The page was closed before finishing.");
        return done ? 0 : 1;
    }
}

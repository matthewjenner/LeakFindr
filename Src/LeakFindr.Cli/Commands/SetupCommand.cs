using LeakFindr.Core.Services;
using Spectre.Console;

namespace LeakFindr.Cli.Commands;

internal sealed class SetupCommand(IAnsiConsole console, OpenServices open) : ServiceCommand<LiveSettings>(console, open)
{
    protected override async Task<int> RunAsync(AppServices services, LiveSettings settings, CancellationToken stop)
    {
        Output.WriteLine("Copy both from Plaid's dashboard, under Developers > Keys. Sandbox and production have different secrets.");
        Save(services.Setup, await AskAsync("Client ID:", stop), await AskAsync("Secret:", stop));
        await services.Setup.VerifyAsync(stop);
        Output.WriteLine("Plaid accepts the keys. They are stored in the Windows credential store.");
        return 0;
    }

    // Spectre gives a string, which cannot be zeroed. It is turned into characters, which Save zeroes, and not kept.
    private async Task<char[]> AskAsync(string question, CancellationToken stop) =>
        (await Output.PromptAsync(new TextPrompt<string>(question).Secret(), stop)).ToCharArray();

    private static void Save(SetupService setup, char[] clientId, char[] secret) => setup.Save(clientId, secret);
}

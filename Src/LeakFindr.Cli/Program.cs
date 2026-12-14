using LeakFindr.Cli.Commands;
using LeakFindr.Core.Redaction;
using LeakFindr.Core.Services;
using LeakFindr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli;

internal static class Program
{
    public static Task<int> Main(string[] args) => CliApp.RunAsync(args, AnsiConsole.Console, AppServicesFactory.Open);
}

/// <summary>Opens the services for sandbox (false) or live (true).</summary>
internal delegate AppServices OpenServices(bool live);

/// <summary>The command tree, built in one place so the tests run exactly what the exe runs.</summary>
internal static class CliApp
{
    public static async Task<int> RunAsync(string[] args, IAnsiConsole console, OpenServices open)
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.SetApplicationName("leakfindr-cli");
            config.ConfigureConsole(console);
            config.Settings.Registrar.RegisterInstance(open);
            // Spectre would print errors itself, with whatever was typed; they go through the redactor instead.
            config.PropagateExceptions();
            // Otherwise an option it does not know, such as a mistyped safety switch, is silently ignored.
            config.UseStrictParsing();
            config.AddCommand<SetupCommand>("setup").WithDescription("Store your Plaid keys in the credential store and check them.");
            config.AddCommand<ConnectCommand>("connect").WithDescription("Connect a bank or card login. Live: uses 1 of Plaid's 10 trial connections.");
            config.AddCommand<ReconnectCommand>("reconnect").WithDescription("Sign in again to a connection that expired. Never uses a new one.");
            config.AddCommand<ConnectionsCommand>("connections").WithDescription("Show the connections and how many trial connections are left.");
            config.AddCommand<AccountsCommand>("accounts").WithDescription("List the connected accounts.");
            config.AddCommand<SyncCommand>("sync").WithDescription("Fetch new transactions.");
            config.AddCommand<ReportCommand>("report").WithDescription("Show recurring charges and where the money goes.");
            config.AddCommand<ImportCommand>("import").WithDescription("Add a card's exported CSV, such as Apple Card. Uses no connection.");
            config.AddCommand<ExportCommand>("export").WithDescription("Write the transactions to an unencrypted CSV file.");
            config.AddCommand<DisconnectCommand>("disconnect").WithDescription("End access to one connection and delete its data.");
            config.AddCommand<WipeCommand>("wipe").WithDescription("End all access and delete all data and keys.");
            config.AddCommand<VersionCommand>("version").WithDescription("Print LeakFindr's version.");
        });
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler onCtrlC = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCtrlC;
        try
        {
            return await app.RunAsync(args, stop.Token);
        }
        catch (OperationCanceledException)
        {
            console.WriteLine("Stopped.");
            return 1;
        }
        catch (Exception error)
        {
            console.WriteLine("error: " + SafeError.ForUser(error));
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCtrlC;
        }
    }
}

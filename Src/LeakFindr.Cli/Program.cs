using LeakFindr.Core.Redaction;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli;

internal static class Program
{
    public static int Main(string[] args) => CliApp.Run(args, AnsiConsole.Console);
}

/// <summary>The command tree, built in one place so the tests run exactly what the exe runs.</summary>
internal static class CliApp
{
    public static int Run(string[] args, IAnsiConsole console)
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.SetApplicationName("leakfindr-cli");
            config.ConfigureConsole(console);
            // Spectre would print errors itself, with whatever was typed; they go through the redactor instead.
            config.PropagateExceptions();
            // Otherwise an option it does not know, such as a mistyped safety switch, is silently ignored.
            config.UseStrictParsing();
            config.AddCommand<Commands.VersionCommand>("version").WithDescription("Print LeakFindr's version.");
        });
        try
        {
            return app.Run(args);
        }
        catch (Exception error)
        {
            console.WriteLine("error: " + SafeError.Describe(error));
            return 1;
        }
    }
}

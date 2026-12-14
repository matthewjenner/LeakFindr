using System.Reflection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace LeakFindr.Cli.Commands;

/// <summary><c>leakfindr-cli version</c>: the version this build carries (Directory.Build.props).</summary>
internal sealed class VersionCommand(IAnsiConsole console) : Command
{
    public override int Execute(CommandContext context, CancellationToken cancellationToken)
    {
        string version = typeof(VersionCommand).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        console.WriteLine("LeakFindr " + version);
        return 0;
    }
}

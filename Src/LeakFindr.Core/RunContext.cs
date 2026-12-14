namespace LeakFindr.Core;

public enum RunMode
{
    Sandbox,
    Live,
}

/// <summary>
/// Whether this run uses the provider's sandbox or Matt's real accounts. Stores need one of these, and the only way
/// to a live one is Platform's <c>RunContexts.Resolve</c>, which refuses inside a Claude Code session: Claude never
/// sees real data.
/// </summary>
public sealed class RunContext
{
    // Claude Code sets these for every command it runs, and child processes inherit them.
    private static readonly string[] ClaudeVariables = ["CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT"];

    private RunContext(RunMode mode) => Mode = mode;

    public static RunContext Sandbox { get; } = new(RunMode.Sandbox);

    public RunMode Mode { get; }

    /// <summary>Keeps sandbox and live secrets, certificates and data apart.</summary>
    public string Scope => Mode == RunMode.Live ? "live" : "sandbox";

    /// <param name="live">Live was asked for explicitly (<c>--live</c>).</param>
    /// <param name="readVariable">Reads an environment variable. Internal, so a front end cannot pass its own.</param>
    /// <exception cref="LiveModeBlockedException">Live was asked for in a Claude Code session.</exception>
    internal static RunContext Resolve(bool live, Func<string, string?> readVariable)
    {
        if (!live)
            return Sandbox;
        if (ClaudeVariables.Any(name => !string.IsNullOrEmpty(readVariable(name))))
            throw new LiveModeBlockedException();
        return new RunContext(RunMode.Live);
    }
}

public sealed class LiveModeBlockedException()
    : InvalidOperationException("Live mode does not run in a Claude Code session. Open your own terminal to use real accounts.");

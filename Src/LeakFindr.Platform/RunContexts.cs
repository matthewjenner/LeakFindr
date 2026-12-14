using LeakFindr.Core;

namespace LeakFindr.Platform;

/// <summary>How a front end gets its <see cref="RunContext"/>: sandbox unless live was asked for and is allowed.</summary>
public static class RunContexts
{
    /// <exception cref="LiveModeBlockedException">Live was asked for in a Claude Code session.</exception>
    public static RunContext Resolve(bool live) => RunContext.Resolve(live, Environment.GetEnvironmentVariable);
}

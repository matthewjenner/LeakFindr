using LeakFindr.Core.Data;

namespace LeakFindr.Core.Services;

/// <summary>Remembers how many connections were ever made. Holds only a number, and outlives disconnecting.</summary>
public interface IConnectionCounter
{
    int Read();

    void Write(int used);
}

/// <summary>
/// Plaid's trial allows ten live connections in total, ever: removing one does not give it back. This counts them, so
/// that none is wasted. Plaid's dashboard has the true number; <see cref="Correct"/> brings this one in line.
/// </summary>
/// <remarks>The sandbox has no limit, so there nothing is counted.</remarks>
public sealed class TrialBudget(RunContext context, IConnectionCounter counter, IDataStore data)
{
    public const int Limit = 10;

    public bool Applies => context.Mode == RunMode.Live;

    // The connections on file are proof of use, in case the counter was lost.
    public int Used => Applies ? Math.Max(counter.Read(), data.Load().Connections.Count) : 0;

    public int Remaining => Math.Max(0, Limit - Used);

    public string Describe() =>
        $"Trial connections: {Used} of {Limit} used, {Remaining} left. Disconnecting never gives one back.";

    public void EnsureOneLeft()
    {
        if (Applies && Remaining == 0)
            throw new LeakFindrException(
                $"All {Limit} trial connections are used, so a new one is not possible. Reconnecting an existing one still is.");
    }

    /// <summary>Counts one before it is made: if the answer gets lost, it is counted rather than forgotten.</summary>
    internal void Take()
    {
        if (!Applies)
            return;
        EnsureOneLeft();
        counter.Write(Used + 1);
    }

    /// <summary>Plaid refused, so the connection was not made after all.</summary>
    internal void GiveBack()
    {
        if (Applies)
            counter.Write(Math.Max(0, counter.Read() - 1));
    }

    /// <summary>Before connections are removed: the count must not shrink with them.</summary>
    internal void KeepAtLeast(int connections)
    {
        if (Applies && counter.Read() < connections)
            counter.Write(connections);
    }

    /// <summary>Sets the count to what Plaid's dashboard shows.</summary>
    public void Correct(int used)
    {
        if (!Applies)
            throw new LeakFindrException("Only live connections are counted. Add --live.");
        int onFile = data.Load().Connections.Count;
        if (used < onFile || used > Limit)
            throw new LeakFindrException($"The count must be between {onFile} (the connections on file) and {Limit}.");
        counter.Write(used);
    }
}

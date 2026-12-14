namespace LeakFindr.Core.Redaction;

/// <summary>
/// The only form in which an exception is logged or shown: its types and redacted messages. No stack trace, no data
/// dictionary and no original object, since those can carry a URL, a header or a response body.
/// </summary>
public static class SafeError
{
    private const int MaxDepth = 5;

    public static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var parts = new List<string>();
        for (Exception? e = error; e is not null && parts.Count < MaxDepth; e = e.InnerException)
            parts.Add(e.GetType().Name + ": " + e.Message);
        return Redactor.Redact(string.Join(" <- ", parts));
    }
}

using LeakFindr.Core.Redaction;

namespace LeakFindr.Core.Diagnostics;

public enum LogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>Where log lines go. Only <see cref="SafeLog"/> writes to one, so every line is redacted.</summary>
public interface ILogSink
{
    void Write(LogLevel level, string line);
}

/// <summary>The app's only logger.</summary>
public sealed class SafeLog(ILogSink sink)
{
    public void Info(string message) => sink.Write(LogLevel.Info, Redactor.Redact(message));

    public void Warning(string message) => sink.Write(LogLevel.Warning, Redactor.Redact(message));

    public void Error(string doing, Exception error) =>
        sink.Write(LogLevel.Error, Redactor.Redact(doing) + " failed: " + SafeError.Describe(error));
}

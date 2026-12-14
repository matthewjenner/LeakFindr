namespace LeakFindr.Core;

/// <summary>A problem worth explaining: its message is written for the person using the app and holds nothing secret.</summary>
public class LeakFindrException(string message) : Exception(message);

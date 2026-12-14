using LeakFindr.Core;

namespace LeakFindr.Platform.Data;

/// <summary>Where local data lives: the user's own app-data folder, never the repository. Sandbox and live are separate.</summary>
public sealed class DataFolder
{
    public DataFolder(RunContext context) : this(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "LeakFindr", context.Scope))
    {
    }

    /// <summary>For tests: a temporary folder.</summary>
    internal DataFolder(string path) => Path = path;

    public string Path { get; }

    /// <summary>Replaces a file in one step, so that a crash leaves the old one or the new one, never half of one.</summary>
    internal void Replace(string name, ReadOnlySpan<byte> content)
    {
        Directory.CreateDirectory(Path);
        string target = System.IO.Path.Combine(Path, name);
        string next = target + ".new";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }
        File.Move(next, target, overwrite: true);
    }

    /// <summary>Deletes a file, and what an interrupted <see cref="Replace"/> may have left of it.</summary>
    internal void Delete(string name)
    {
        if (!Directory.Exists(Path))
            return;
        string target = System.IO.Path.Combine(Path, name);
        File.Delete(target);
        File.Delete(target + ".new");
    }

    internal byte[]? Read(string name)
    {
        string file = System.IO.Path.Combine(Path, name);
        return File.Exists(file) ? File.ReadAllBytes(file) : null;
    }
}

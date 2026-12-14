using System.Text;
using LeakFindr.Core;
using LeakFindr.Core.Files;

namespace LeakFindr.Platform.Data;

/// <summary>Files a person names, for import and export.</summary>
public sealed class UserFiles : IUserFiles
{
    /// <summary>Far above years of card transactions.</summary>
    private const long MaxLength = 20 * 1024 * 1024;

    public string Read(string path)
    {
        try
        {
            var file = new FileInfo(Path.GetFullPath(path));
            if (!file.Exists)
                throw new LeakFindrException("There is no file with that name.");
            if (file.Length > MaxLength)
                throw new LeakFindrException("The file is too large to be a card's transactions.");
            return File.ReadAllText(file.FullName, Encoding.UTF8);
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            throw new LeakFindrException($"The file could not be read ({e.GetType().Name}).");
        }
    }

    public string WriteNew(string path, string content)
    {
        try
        {
            string target = Path.GetFullPath(path);
            string folder = Path.GetDirectoryName(target) ?? throw new LeakFindrException("That is not a file name.");
            if (!Directory.Exists(folder))
                throw new LeakFindrException("That folder does not exist.");
            if (IsInGitRepository(folder))
                throw new LeakFindrException("That folder is inside a git repository, where bank data could be committed. Choose another one.");
            if (File.Exists(target))
                throw new LeakFindrException("There is already a file with that name. Choose another one.");
            // CreateNew as well, in case the file appeared in between.
            using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(Encoding.UTF8.GetBytes(content));
            return target;
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            throw new LeakFindrException($"The file could not be written ({e.GetType().Name}).");
        }
    }

    /// <summary>Looks upward for .git, which is a folder, or a file in worktrees and submodules. Follows links on the way.</summary>
    internal static bool IsInGitRepository(string folder)
    {
        for (DirectoryInfo? current = new(folder); current is not null; current = current.Parent)
        {
            string git = Path.Combine(current.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
                return true;
            // A drive's root is never a link, and asking about one fails.
            if (current.Parent is not null && current.ResolveLinkTarget(returnFinalTarget: true) is { } real && IsInGitRepository(real.FullName))
                return true;
        }
        return false;
    }

    private static bool IsFileProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;
}

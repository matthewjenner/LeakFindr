using LeakFindr.Core;
using LeakFindr.Platform.Data;

namespace LeakFindr.Platform.Tests;

public sealed class UserFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("leakfindr-test-").FullName;
    private readonly UserFiles _files = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void AFileIsWrittenOnceAndRead()
    {
        string path = Path.Combine(_folder, "synthetic.csv");
        _files.WriteNew(path, "synthetic").Should().Be(path);
        _files.Read(path).Should().Be("synthetic");
        FluentActions.Invoking(() => _files.WriteNew(path, "other")).Should().Throw<LeakFindrException>().WithMessage("*already*");
        _files.Read(path).Should().Be("synthetic");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingIsWrittenAnywhereInsideAGitRepository(bool gitIsAFolder)
    {
        // A file in worktrees and submodules.
        string git = Path.Combine(_folder, ".git");
        if (gitIsAFolder)
            Directory.CreateDirectory(git);
        else
            File.WriteAllText(git, "gitdir: elsewhere");
        string deep = Directory.CreateDirectory(Path.Combine(_folder, "a", "b")).FullName;
        foreach (string folder in new[] { _folder, deep })
        {
            string path = Path.Combine(folder, "synthetic.csv");
            FluentActions.Invoking(() => _files.WriteNew(path, "x")).Should().Throw<LeakFindrException>().WithMessage("*git repository*");
            File.Exists(path).Should().BeFalse();
        }
    }

    [Fact]
    public void ThisRepositoryIsRecognized() => UserFiles.IsInGitRepository(AppContext.BaseDirectory).Should().BeTrue();

    [Fact]
    public void MissingFilesAndFoldersAreExplained()
    {
        string missing = Path.Combine(_folder, "missing", "synthetic.csv");
        FluentActions.Invoking(() => _files.Read(missing)).Should().Throw<LeakFindrException>();
        FluentActions.Invoking(() => _files.WriteNew(missing, "x")).Should().Throw<LeakFindrException>().WithMessage("*folder does not exist*");
    }
}

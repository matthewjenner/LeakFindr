using System.Text;
using LeakFindr.Core;
using LeakFindr.Core.Data;
using LeakFindr.Platform.Data;
using LeakFindr.Tests;

namespace LeakFindr.Platform.Tests;

/// <summary>Encrypted storage in a temporary folder, with synthetic data.</summary>
public sealed class DataStoreTests : IDisposable
{
    private readonly DataFolder _folder = new(Path.Combine(Path.GetTempPath(), "leakfindr-test-" + Guid.NewGuid().ToString("N")));
    private readonly MemorySecrets _secrets = new();

    private static AppData Sample { get; } = AppData.Empty
        .WithConnection(new Connection("item1", "ins_1", "Synthetic Bank", new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), "c1"))
        .WithAccounts("item1", FakeProvider.Accounts)
        .WithChanges([FakeProvider.Purchase("t1", 12.34m)], []);

    private string File => Path.Combine(_folder.Path, EncryptedDataStore.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_folder.Path))
            Directory.Delete(_folder.Path, recursive: true);
    }

    [Fact]
    public void WhatIsSavedIsLoaded()
    {
        Store().Load().Should().BeEquivalentTo(AppData.Empty);
        Store().Save(Sample);
        Store().Load().Should().BeEquivalentTo(Sample);
    }

    [Fact]
    public void NothingReadableReachesTheDisk()
    {
        Store().Save(Sample);
        foreach (string path in Directory.GetFiles(_folder.Path))
        {
            string content = Encoding.Latin1.GetString(System.IO.File.ReadAllBytes(path));
            Canary.AssertAbsent(content);
            content.Should().NotContain("Synthetic").And.NotContain("12.34");
        }
    }

    [Fact]
    public void EverySaveLooksDifferent()
    {
        Store().Save(Sample);
        byte[] first = System.IO.File.ReadAllBytes(File);
        Store().Save(Sample);
        System.IO.File.ReadAllBytes(File).Should().NotEqual(first);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(60)]
    public void AChangedFileIsRefused(int position)
    {
        Store().Save(Sample);
        byte[] content = System.IO.File.ReadAllBytes(File);
        content[position] ^= 1;
        System.IO.File.WriteAllBytes(File, content);
        FluentActions.Invoking(() => Store().Load()).Should().Throw<LeakFindrException>().WithMessage("*damaged*");
    }

    [Fact]
    public void ASandboxFileDoesNotPassForALiveOne()
    {
        Store().Save(Sample);
        FluentActions.Invoking(() => Store(live: true).Load()).Should().Throw<LeakFindrException>();
    }

    [Fact]
    public void AMissingKeyNeverOverwritesTheData()
    {
        Store().Save(Sample);
        byte[] before = System.IO.File.ReadAllBytes(File);
        _secrets.Stored.Clear();
        FluentActions.Invoking(() => Store().Load()).Should().Throw<LeakFindrException>();
        FluentActions.Invoking(() => Store().Save(AppData.Empty)).Should().Throw<LeakFindrException>();
        System.IO.File.ReadAllBytes(File).Should().Equal(before);
    }

    [Fact]
    public void TheConnectionCountIsKeptAndNeverGuessed()
    {
        var counter = new FileConnectionCounter(_folder);
        counter.Read().Should().Be(0);
        counter.Write(7);
        new FileConnectionCounter(_folder).Read().Should().Be(7);
        _folder.Replace(FileConnectionCounter.FileName, "x"u8);
        FluentActions.Invoking(() => counter.Read()).Should().Throw<LeakFindrException>();
    }

    private EncryptedDataStore Store(bool live = false) => new(RunContext.Resolve(live, _ => null), _folder, _secrets);
}

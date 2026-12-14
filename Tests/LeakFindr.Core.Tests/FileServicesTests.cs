using LeakFindr.Core.Data;
using LeakFindr.Core.Files;
using LeakFindr.Core.Reports;
using LeakFindr.Tests;

namespace LeakFindr.Core.Tests;

public sealed class FileServicesTests
{
    private const string Header = "Transaction Date,Clearing Date,Description,Merchant,Category,Type,Amount (USD),Purchased By\n";

    private const string Statement = Header
        + "12/01/2026,12/02/2026,\"SYNTHETIC CAFE, 12 MAIN ST\",Synthetic Cafe,Restaurants,Purchase,4.50,Someone\n"
        + "12/01/2026,12/02/2026,\"SYNTHETIC CAFE, 12 MAIN ST\",Synthetic Cafe,Restaurants,Purchase,4.50,Someone\n"
        + "12/03/2026,12/04/2026,ACH DEPOSIT,Ach Deposit,Payment,Payment,-250.00,Someone\n"
        + "12/05/2026,12/06/2026,SYNTHETIC SHOP,Synthetic Shop,Other,Refund,-20.00,Someone\n";

    private readonly FakeWorld _world = new(live: true);

    [Fact]
    public void AStatementIsImportedWithoutUsingAConnection()
    {
        Import(Statement).Should().Be(new ImportResult("Apple Card", 4, 0));
        AppData stored = _world.Data.Stored;
        stored.Transactions.Select(t => t.Amount).Should().BeEquivalentTo([4.50m, 4.50m, -250m, -20m]);
        stored.Transactions.Count(t => t.Category == "FOOD_AND_DRINK").Should().Be(2);
        stored.Transactions.Single(t => t.Amount == -250m).Should().Match<Transaction>(t => Spending.IsMovement(t));
        _world.Services.Budget.Used.Should().Be(0);
        _world.Services.Accounts.List().Should().ContainSingle().Which.Institution.Should().Be("Imported");
    }

    [Fact]
    public void AnOverlappingFileAddsOnlyWhatIsNew()
    {
        Import(Statement);
        Import(Statement + "12/09/2026,12/10/2026,SYNTHETIC BOOKS,Synthetic Books,Shopping,Purchase,12.00,Someone\n")
            .Should().Be(new ImportResult("Apple Card", 1, 4));
        _world.Services.Accounts.List().Should().ContainSingle();
    }

    [Fact]
    public void AFileWithTheOppositeSignMeansTheSame()
    {
        Import(Header
            + "12/01/2026,12/02/2026,CAFE,Cafe,Restaurants,Purchase,-4.50,Someone\n"
            + "12/03/2026,12/04/2026,ACH DEPOSIT,,Payment,Payment,250.00,Someone\n");
        _world.Data.Stored.Transactions.Select(t => t.Amount).Should().BeEquivalentTo([4.50m, -250m]);
    }

    [Fact]
    public void ColumnsAreFoundByName()
    {
        Import((char)0xFEFF + "Type,Amount,Date,Description\r\nPurchase,\"1,234.50\",2026-12-01,SHOP\r\n");
        _world.Data.Stored.Transactions.Single().Amount.Should().Be(1234.50m);
    }

    [Theory]
    [InlineData("", "*empty*")]
    [InlineData("Date,Description,Amount\n12/01/2026,X,1\n", "*no column named \"Type\"*")]
    [InlineData(Header + "12/01/2026,x\n", "Row 2 has 2 values*")]
    [InlineData(Header + "soon,,X,X,Other,Purchase,1,Y\n", "Row 2 has a date*")]
    [InlineData(Header + "12/01/2026,,X,X,Other,Purchase,lots,Y\n", "Row 2 has an amount*")]
    [InlineData(Header + "12/01/2026,,X,X,Other,Payment,1,Y\n", "*no rows of the type Purchase*")]
    [InlineData(Header + "12/01/2026,,\"X,X,Other,Purchase,1,Y\n", "*incomplete*")]
    public void AFileThatDoesNotFitIsRefusedWhole(string text, string message)
    {
        FluentActions.Invoking(() => Import(text)).Should().Throw<LeakFindrException>().WithMessage(message);
        _world.Data.Stored.Should().BeSameAs(AppData.Empty);
    }

    [Fact]
    public void ImportErrorsDoNotQuoteTheFile()
    {
        foreach (string leak in Canary.Leaks)
        {
            string quoted = "\"" + leak.Replace("\"", "\"\"") + "\"";
            foreach (string text in new[] { quoted + "\n", Header + quoted + ",,X,X,Other,Purchase,1,Y\n", Header + "12/01/2026,,X,X,Other,Purchase," + quoted + ",Y\n" })
                Canary.AssertAbsent(FluentActions.Invoking(() => Import(text)).Should().Throw<LeakFindrException>().Which.ToString());
        }
    }

    [Fact]
    public void AnExportHoldsTheTransactionsAndNoCanary()
    {
        Transaction[] leaks = [.. Canary.Leaks.Select((leak, i) => FakeProvider.Purchase("t" + i) with { Description = leak, Merchant = leak })];
        _world.Data.Stored = AppData.Empty
            .WithConnection(new Connection("item1", "ins_1", "Synthetic Bank", DateTimeOffset.UnixEpoch))
            .WithAccounts("item1", FakeProvider.Accounts)
            .WithChanges([.. leaks, FakeProvider.Purchase("old") with { Date = new DateOnly(2025, 1, 1) }], []);
        ExportResult result = _world.Services.Export.Export("out.csv", 120, accepted: true);
        result.Should().Be(new ExportResult("out.csv", leaks.Length));
        string written = _world.Files.Stored["out.csv"];
        written.Should().StartWith("Date,Institution,Account,Number,").And.Contain("Synthetic Bank");
        Canary.AssertAbsent(written);
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@x")]
    public void AnExportCannotRunFormulasInASpreadsheet(string text) => Csv.Safe(text).Should().Be("'" + text);

    [Fact]
    public void WithoutAcceptingTheWarningNothingIsWritten()
    {
        FluentActions.Invoking(() => _world.Services.Export.Export("out.csv", 120, accepted: false)).Should().Throw<LeakFindrException>();
        FluentActions.Invoking(() => _world.Services.Export.Export("out.txt", 120, accepted: true)).Should().Throw<LeakFindrException>();
        _world.Files.Stored.Should().BeEmpty();
    }

    [Fact]
    public void WhatIsWrittenCanBeRead() =>
        Csv.Read(Csv.Line("a,b", "say \"hi\"", "two\nlines", "")).Should().ContainSingle().Which.Should().Equal("a,b", "say \"hi\"", "two\nlines", "");

    private ImportResult Import(string text)
    {
        _world.Files.Stored["statement"] = text;
        return _world.Services.Import.Import("statement");
    }
}

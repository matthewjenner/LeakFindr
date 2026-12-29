using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using LeakFindr.App.ViewModels;
using LeakFindr.Core.Data;
using LeakFindr.Core.Files;
using LeakFindr.Core.Providers;
using LeakFindr.Tests;

namespace LeakFindr.App.Tests;

public sealed class MainWindowTests
{
    [Fact]
    public Task ItOpensInTheSandboxAndSaysSo() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Window.Title.Should().Be("LeakFindr - Sandbox");
        ui.Shown.Should().Contain("Sandbox: made-up data").And.NotContain("LIVE");
        ui.Shown.Should().Contain("Nothing to show yet");
    });

    [Fact]
    public Task LiveIsShownOnlyWhenAskedForAndNothingCrossesOver() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Connect();
        ui.Click("GoLiveButton");
        ui.Window.Title.Should().Be("LeakFindr - LIVE");
        ui.Shown.Should().Contain("LIVE: your real accounts").And.NotContain("Synthetic Bank");
        ui.Connect();
        ui.Shown.Should().Contain("Synthetic Bank");
        ui.Click("GoSandboxButton");
        ui.Click(ui.InRow("disconnect"));
        ui.Click("YesButton");
        ui.Sandbox.Data.Stored.Connections.Should().BeEmpty();
        ui.Live.Data.Stored.Connections.Should().ContainSingle();
    });

    [Fact]
    public Task BlockedLiveModeIsExplainedAndStaysInTheSandbox() => TestApp.Run(() =>
    {
        using var ui = new UiHarness(liveAllowed: false);
        ui.Click("GoLiveButton");
        ui.Window.Title.Should().Be("LeakFindr - Sandbox");
        ui.Named<TextBlock>("ProblemText").Text.Should().Contain("Live mode does not run in a Claude Code session.");
    });

    [Fact]
    public Task KeysGoToTheCredentialStoreAndNowhereElse() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Open("Settings");
        ui.Type("ClientIdBox", Canary.ClientId);
        ui.Type("ApiSecretBox", Canary.ApiSecret);
        ui.Named<TextBox>("ApiSecretBox").PasswordChar.Should().Be('*');
        ui.Click("SaveKeysButton");
        ui.Named<TextBlock>("NoticeText").Text.Should().StartWith("Plaid accepts the keys.");
        ui.Sandbox.Secrets.Stored.Values.Should().BeEquivalentTo(Canary.ClientId, Canary.ApiSecret);
        ui.Named<TextBox>("ClientIdBox").Text.Should().BeNullOrEmpty();
        ui.Named<TextBox>("ApiSecretBox").Text.Should().BeNullOrEmpty();
        ui.AssertNoCanary();
    });

    [Fact]
    public Task KeysThatAreRefusedAreClearedToo() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Open("Settings");
        ui.Type("ClientIdBox", Canary.ClientId);
        ui.Type("ApiSecretBox", Canary.Token);
        ui.Click("SaveKeysButton");
        ui.Named<TextBlock>("ProblemText").Text.Should().Contain("letters and digits only");
        ui.Sandbox.Secrets.Stored.Should().BeEmpty();
        ui.Named<TextBox>("ApiSecretBox").Text.Should().BeNullOrEmpty();
        ui.AssertNoCanary();
    });

    [Fact]
    public Task ALiveConnectionIsKeptOnlyAfterItsCostAndAccountsWereShown() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Live.Counter.Used = 3;
        ui.Click("GoLiveButton");
        ui.Open("Settings");
        ui.Click("ConnectButton");
        ui.Shown.Should().Contain("Keep Synthetic Bank?").And.Contain("1 of your 7 remaining").And.Contain("Everyday Card").And.Contain("...1234");
        ui.AssertNoCanary();
        ui.Live.Provider.Exchanges.Should().Be(0);

        // Enter must not agree to it.
        ui.Press(PhysicalKey.Enter);
        ui.Live.Provider.Exchanges.Should().Be(0);
        ui.Click("NoButton");
        ui.Live.Provider.Exchanges.Should().Be(0);
        ui.Live.Counter.Used.Should().Be(3);

        ui.Connect();
        ui.Live.Provider.Exchanges.Should().Be(1);
        ui.Shown.Should().Contain("4 of 10 used, 6 left");
    });

    [Fact]
    public Task TheSameBankAgainMustBeOnPurpose() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Connect();
        ui.Click("ConnectButton");
        ui.Shown.Should().Contain("is already connected");
        ui.Named<Button>("YesButton").IsEffectivelyEnabled.Should().BeFalse();
        ui.Click("TickBox");
        ui.Click("YesButton");
        ui.Sandbox.Provider.Exchanges.Should().Be(2);
    });

    [Fact]
    public Task TheWindowStaysOpenWhileAConnectionIsStored() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        var answer = new TaskCompletionSource();
        ui.Sandbox.Provider.ExchangeWaitsFor = answer.Task;
        ui.Open("Settings");
        ui.Click("ConnectButton");
        ui.Model.Desk.Question!.AcceptCommand.Execute(null);
        ui.Until(() => ui.Sandbox.Provider.Exchanges == 1);
        ui.IsShown("StopButton").Should().BeFalse();
        ui.Window.Close();
        ui.Window.IsVisible.Should().BeTrue();
        answer.SetResult();
        ui.Settle();
        ui.Sandbox.Data.Stored.Connections.Should().ContainSingle();
        ui.Window.Close();
        ui.Window.IsVisible.Should().BeFalse();
    });

    [Fact]
    public Task WaitingForTheBrowserCanBeStopped() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Sandbox.Provider.LinkWaitsFor = new TaskCompletionSource().Task;
        ui.Open("Settings");
        ui.Named<Button>("ConnectButton").Command!.Execute(null);
        ui.Until(() => ui.IsShown("StopButton"));
        ui.Click("StopButton");
        ui.Named<TextBlock>("NoticeText").Text.Should().Be("Stopped.");
        ui.Sandbox.Provider.Exchanges.Should().Be(0);
    });

    [Fact]
    public Task ReconnectingUsesNoConnection() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Connect();
        ui.Sandbox.Provider.Changes = _ => throw new ProviderException(ProviderProblem.NeedsReconnect, "synthetic");
        ui.Open("Sync");
        ui.Click("SyncButton");
        ui.Shown.Should().Contain("use Reconnect in Settings");
        ui.Open("Settings");
        ui.Shown.Should().Contain("The bank wants you to sign in again.");
        ui.Click(ui.InRow("reconnect"));
        ui.Sandbox.Provider.Reconnects.Should().Be(1);
        ui.Sandbox.Provider.Exchanges.Should().Be(1);
        ui.Shown.Should().NotContain("The bank wants you to sign in again.");
    });

    [Fact]
    public Task SyncFillsTheReportAndNoPageShowsACanary() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Sandbox.Provider.Changes = _ => FakeProvider.Page(
        [
            .. Enumerable.Range(0, 5).Select(i => FakeProvider.Purchase("s" + i, 15.49m) with { Date = new DateOnly(2026, 12, 5).AddMonths(-i) }),
            .. Canary.Leaks.Select((leak, i) => FakeProvider.Purchase("l" + i, 50m + i) with { Merchant = leak, Description = leak, Category = leak }),
        ]);
        ui.Connect();
        ui.Open("Sync");
        ui.Click("SyncButton");
        ui.Shown.Should().Contain("Up to date");
        ui.AssertNoCanary();
        ui.Open("Report");
        ui.Shown.Should().Contain("Synthetic Streaming").And.Contain("Monthly").And.Contain("$15.49").And.Contain("$185.88");
        ui.AssertNoCanary();
        ui.Open("Accounts");
        ui.Shown.Should().Contain("Everyday Card").And.Contain("...1234");
        ui.AssertNoCanary();
        ui.Open("Settings");
        ui.AssertNoCanary();
    });

    [Fact]
    public Task ErrorsAreShownWithoutCanaries() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Connect();
        ui.Open("Sync");
        foreach (string leak in Canary.Leaks)
        {
            // One the services expect, and one that nobody does.
            ui.Sandbox.Provider.Changes = _ => throw new ProviderException(ProviderProblem.Refused, leak);
            ui.Click("SyncButton");
            ui.IsShown("ProblemBar").Should().BeTrue();
            ui.AssertNoCanary();
            ui.Sandbox.Provider.Changes = _ => throw new InvalidOperationException(leak);
            ui.Click("SyncButton");
            ui.Named<TextBlock>("ProblemText").Text.Should().StartWith("InvalidOperationException");
            ui.AssertNoCanary();
        }
    });

    [Fact]
    public Task AStatementIsImported() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Sandbox.Files.Stored["statement"] = "Date,Description,Type,Amount\n12/01/2026,SHOP,Purchase,5.00\n";
        ui.Open("Settings");
        ui.Click("ImportButton");
        ui.Sandbox.Data.Stored.Transactions.Should().BeEmpty("no file was chosen");
        ui.Files.Statement = "statement";
        ui.Click("ImportButton");
        ui.Named<TextBlock>("NoticeText").Text.Should().StartWith("Apple Card: 1 transactions added");
        ui.Shown.Should().Contain("Imported from a file");
    });

    [Fact]
    public Task ExportShowsItsWarningFirst() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Files.ExportTo = "out.csv";
        ui.Open("Settings");
        ui.Click("ExportButton");
        ui.Named<TextBlock>("QuestionWarning").Text.Should().Be(ExportService.Warning);
        ui.Press(PhysicalKey.Escape);
        ui.Files.Asked.Should().Be(0);
        ui.Sandbox.Files.Stored.Should().BeEmpty();
        ui.Click("ExportButton");
        ui.Click("YesButton");
        ui.Sandbox.Files.Stored.Should().ContainKey("out.csv");
    });

    [Fact]
    public Task WipingTakesTheTypedWord() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Connect();
        ui.Click("WipeButton");
        ui.Named<Button>("YesButton").IsEffectivelyEnabled.Should().BeFalse();
        ui.Type("WordBox", "wip");
        ui.Named<Button>("YesButton").IsEffectivelyEnabled.Should().BeFalse();
        ui.Type("WordBox", "wipe");
        ui.Click("YesButton");
        ui.Sandbox.Data.Deleted.Should().BeTrue();
        ui.Sandbox.Provider.Removed.Should().Be(1);
        ui.Sandbox.Secrets.Stored.Should().BeEmpty();
    });

    [Fact]
    public Task WhatCannotBeRevokedIsKeptAndSaid() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Connect();
        ui.Sandbox.Provider.Removals.Enqueue(ProviderProblem.NoAnswer);
        ui.Click("WipeButton");
        ui.Type("WordBox", "wipe");
        ui.Click("YesButton");
        ui.Named<TextBlock>("ProblemText").Text.Should().Contain("could not be ended at Plaid");
        ui.Sandbox.Data.Stored.Connections.Should().ContainSingle();
    });

    [Fact]
    public Task TheLiveCountCanBeCorrected() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Open("Settings");
        ui.IsShown("CountPanel").Should().BeFalse();
        ui.Click("GoLiveButton");
        ui.Type("UsedBox", "4");
        ui.Click("CorrectButton");
        ui.Live.Counter.Used.Should().Be(4);
        ui.Shown.Should().Contain("4 of 10 used");
        ui.Type("UsedBox", "11");
        ui.Click("CorrectButton");
        ui.Live.Counter.Used.Should().Be(4);
        ui.IsShown("ProblemBar").Should().BeTrue();
    });

    [Fact]
    public Task DamagedDataIsExplained() => TestApp.Run(() =>
    {
        using var ui = new UiHarness();
        ui.Live.Data.Unreadable = true;
        ui.Click("GoLiveButton");
        ui.Named<TextBlock>("ProblemText").Text.Should().Contain("The data is damaged.");
    });

    /// <summary>
    /// Draws the window with made-up data for a person to look at, only when LEAKFINDR_SHOTS names a folder.
    /// </summary>
    [Fact]
    public Task Screenshots() => TestApp.Run(() =>
    {
        string? folder = Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS");
        if (string.IsNullOrEmpty(folder))
            return;
        Directory.CreateDirectory(folder);
        using var ui = new UiHarness();
        Shoot("1-empty");
        ui.Sandbox.Provider.Changes = _ => FakeProvider.Page([.. MadeUp()]);
        ui.Open("Settings");
        ui.Click("ConnectButton");
        Shoot("2-keep");
        ui.Click("YesButton");
        ui.Open("Sync");
        ui.Click("SyncButton");
        Shoot("3-sync");
        ui.Open("Report");
        ui.Model.Desk.ClearMessages();
        Shoot("4-report");
        ui.Named<ItemsControl>("OneOffList").BringIntoView();
        Shoot("5-report-end");
        ui.Open("Accounts");
        Shoot("6-accounts");
        ui.Click("GoLiveButton");
        ui.Connect();
        Shoot("7-settings-live");
        ui.Click("WipeButton");
        Shoot("8-wipe");

        void Shoot(string name)
        {
            ui.Settle();
            using WriteableBitmap? frame = ui.Window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    });

    private static IEnumerable<Transaction> MadeUp()
    {
        (string Merchant, decimal Amount, string Category)[] monthly =
            [("Example Music", 11.99m, "ENTERTAINMENT"), ("Example Fitness Club", 45m, "PERSONAL_CARE"), ("Example Cloud Storage", 2.99m, "GENERAL_SERVICES")];
        (string Merchant, decimal Amount, string Category)[] once =
            [("Example Furniture", 640m, "HOME_IMPROVEMENT"), ("Example Air", 412.30m, "TRAVEL"), ("Example Grocery", 96.12m, "FOOD_AND_DRINK")];
        for (int month = 0; month < 6; month++)
        {
            foreach ((string merchant, decimal amount, string category) in monthly)
                yield return Charge(merchant, month == 0 && merchant == "Example Music" ? 12.99m : amount, category, new DateOnly(2026, 12, 3).AddMonths(-month));
            yield return Charge("Example Power", 80m + 13 * month, "RENT_AND_UTILITIES", new DateOnly(2026, 12, 8).AddMonths(-month));
            if (month > 2)
                yield return Charge("Example News", 9m, "ENTERTAINMENT", new DateOnly(2026, 12, 10).AddMonths(-month));
        }
        foreach ((string merchant, decimal amount, string category) in once)
            yield return Charge(merchant, amount, category, new DateOnly(2026, 11, 20));

        static Transaction Charge(string merchant, decimal amount, string category, DateOnly date) =>
            FakeProvider.Purchase(merchant + date, amount) with { Merchant = merchant, Description = merchant, Category = category, Date = date };
    }
}

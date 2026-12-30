using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Path = System.IO.Path;

namespace LeakFindr.Mail.App.Tests;

public sealed class MailWindowTests
{
    private const string Old = "old.me@example.org";

    [Fact]
    public Task OutsideTheSandboxNothingIsReadAndNothingCanBeUsed() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old, sandboxed: false);
        ui.ReadFrom.Should().BeNull();
        ui.Shown.Should().Contain("Open Mail with the launcher.").And.NotContain("Acme Films");
        ui.Named<Button>("ReadAgainButton").IsEffectivelyEnabled.Should().BeFalse();
        ui.Named<TabItem>("SettingsTab").IsEffectivelyEnabled.Should().BeFalse();
        Sandbox.IsOn.Should().BeFalse("these tests do not run in one");
    });

    [Fact]
    public Task TheOldAddressIsAskedForOnce() => TestApp.Run(() =>
    {
        using var ui = new MailHarness();
        ui.Click("SettingsTab");
        ui.Type("AddressBox", Old);
        ui.Click("SaveAddressButton");
        ui.Shown.Should().Contain("You will not be asked again");

        ui.Reopen();
        ui.ReadFrom.Should().Be(MailHarness.Folder);
        ui.Shown.Should().Contain("5 messages read").And.Contain("Acme Films").And.Contain("$15.49 monthly");
        ui.Click("AccountsTab");
        ui.Shown.Should().Contain("Savings Bank");
        ui.Click("SettingsTab");
        ui.Named<TextBox>("AddressBox").Text.Should().Be(Old);
        ui.Shown.Should().Contain(MailHarness.Folder);
    });

    [Fact]
    public Task NothingFromTheMailIsStored() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old);
        ui.Click("AccountsTab");
        ui.Click(ui.All<CheckBox>().First());
        ui.Shown.Should().Contain("1 of 2 ticked.");
        ui.SettingsText.Should().Contain(Old).And.NotContain("Acme").And.NotContain("Savings").And.NotContain("invalid");
        ui.Reopen();
        ui.Click("AccountsTab");
        ui.Shown.Should().Contain("2 to move.");
    });

    [Fact]
    public Task SortingIsRememberedAndKeepsTheTicks() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old);
        ui.Read = _ => new MailFolderContent(
        [
            MailHarness.Mail("Zebra Films", "x@zebra.invalid", "Your plan renews soon", "Your monthly plan renews on January 12 for $5.00."),
            MailHarness.Mail("Acme Films", "x@acmefilms.invalid", "Your plan renews soon", "Your monthly plan renews on January 20 for $15.49."),
        ], 0);
        ui.Click("ReadAgainButton");
        First("Acme", "Zebra");
        ui.SortBy("Price, lowest first");
        First("Zebra", "Acme");

        ui.Click("AccountsTab");
        First("Zebra", "Acme");
        ui.Click(ui.All<CheckBox>().First());
        ui.SortBy("Name");
        First("Acme", "Zebra");
        ui.All<CheckBox>().Select(c => c.IsChecked).Should().Equal(false, true);
        ui.Shown.Should().Contain("1 of 2 ticked.");

        ui.Reopen();
        ui.Box("Sort by").SelectedItem.Should().Be("Price, lowest first");
        First("Zebra", "Acme");
        ui.Click("JunkTab");
        ui.Box("Sort by").SelectedItem.Should().Be("Most a month");
        ui.SettingsText.Should().Contain(Old, "sorting must not forget it");

        void First(string first, string second) =>
            ui.Shown.IndexOf(first + " Films", StringComparison.Ordinal).Should().BeInRange(0, ui.Shown.IndexOf(second + " Films", StringComparison.Ordinal));
    });

    [Fact]
    public Task JunkIsTickedAndNothingOfItIsStored() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old);
        ui.Read = _ => new MailFolderContent(
        [
            Deals("Loud Deals", UnsubscribeBy.OneClick),
            Deals("More Deals", UnsubscribeBy.Page),
            Deals("Old Deals", UnsubscribeBy.None),
            Deals("Forged Deals", UnsubscribeBy.Page) with { SenderCheck = SenderCheck.Failed },
        ], 0);
        ui.Click("JunkTab");
        ui.Click("ReadAgainButton");
        ui.Shown.Should().Contain("One click: 1 senders, 1 messages").And.Contain("None ticked.");
        ui.SortBy("Can unsubscribe first");
        ui.All<CheckBox>().Should().HaveCount(2, "the others cannot be helped with, or must not get an answer");
        ui.Click(ui.All<CheckBox>().First());
        ui.Shown.Should().Contain("1 ticked, 1 of them with one click.");
        if (Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS") is { Length: > 0 } folder)
            ui.Save(Path.Combine(folder, "mail-junk-ticked.png"));
        ui.SortBy("Last mail, oldest first");
        ui.All<CheckBox>().Count(c => c.IsChecked == true).Should().Be(1);
        ui.SettingsText.Should().NotContain("Deals").And.NotContain("invalid");
        ui.Reopen();
        ui.Click("JunkTab");
        ui.Shown.Should().Contain("None ticked.");

        static MailMessage Deals(string name, UnsubscribeBy by) =>
            MailHarness.Mail(name, $"x@{name.Replace(" ", "").ToLowerInvariant()}.invalid", "Everything must go", "Unsubscribe")
                with { IsBulk = true, CanUnsubscribe = true, UnsubscribeBy = by };
    });

    [Fact]
    public Task ThePeriodHoldsForAllListsAndIsRemembered() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old);
        ui.Read = _ => new MailFolderContent([.. Both("New", 2026), .. Both("Old", 2020)], 0);
        ui.Click("ReadAgainButton");
        foreach (string page in new[] { "Subscriptions", "Junk", "Accounts" })
        {
            ui.Click(page + "Tab");
            ui.Box("Last mail").SelectedItem.Should().Be("Last 3 years");
            ui.Shown.Should().Contain("New ").And.NotContain("Old Deals").And.NotContain("Old Films").And.Contain("1 with only older mail not shown.");
        }
        ui.Shown.Should().Contain("1 to move.");

        ui.Click("JunkTab");
        ui.Choose("Last mail", "Any time");
        ui.Shown.Should().Contain("Old Deals").And.NotContain("not shown.");
        ui.Click(ui.All<CheckBox>().Last());
        ui.Shown.Should().Contain("1 ticked");
        if (Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS") is { Length: > 0 } folder)
            ui.Save(Path.Combine(folder, "mail-junk-period.png"));
        ui.Choose("Last mail", "Last 12 months");
        ui.Shown.Should().Contain("None ticked.", "nobody should be unsubscribed from unseen");

        ui.Reopen();
        ui.Box("Last mail").SelectedItem.Should().Be("Last 12 months");
        ui.Shown.Should().Contain("New Films").And.NotContain("Old Films");

        static MailMessage[] Both(string name, int year)
        {
            var date = new DateTimeOffset(new DateTime(year, 12, 20, 12, 0, 0));
            string from = name.ToLowerInvariant();
            return
            [
                MailHarness.Mail(name + " Films", $"x@{from}films.invalid", "Your plan renews soon", "Your monthly plan renews for $5.00.") with { Date = date },
                MailHarness.Mail(name + " Deals", $"x@{from}deals.invalid", "Everything must go", "Unsubscribe")
                    with { Date = date, IsBulk = true, CanUnsubscribe = true, UnsubscribeBy = UnsubscribeBy.Page },
            ];
        }
    });

    [Fact]
    public Task TheSpinnerTurnsWhileItReads() => TestApp.Run(() =>
    {
        using var ui = new MailHarness();
        ui.All<Arc>().Should().BeEmpty();
        using var disk = new ManualResetEventSlim();
        ui.Read = _ =>
        {
            disk.Wait(TimeSpan.FromSeconds(10));
            return new MailFolderContent([], 0);
        };
        ui.WhileReading(() =>
        {
            ui.All<Arc>().Should().ContainSingle();
            ui.Shown.Should().Contain("Reading your messages.");
            if (Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS") is { Length: > 0 } folder)
                ui.Save(Path.Combine(folder, "mail-reading.png"));
            disk.Set();
        });
        ui.All<Arc>().Should().BeEmpty();
    });

    /// <summary>Drawing thousands of rows at once would freeze the window.</summary>
    [Theory]
    [InlineData("Subscriptions")]
    [InlineData("Junk")]
    [InlineData("Accounts")]
    public Task OnlyTheRowsInViewAreMade(string page) => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old);
        ui.Read = _ => new MailFolderContent(
        [
            .. Enumerable.Range(1000, 3000).Select(i =>
                page == "Junk"
                    ? MailHarness.Mail($"Shop {i}", $"x@shop{i}.invalid", "Everything must go", "Unsubscribe") with { IsBulk = true, CanUnsubscribe = true }
                    : MailHarness.Mail($"Shop {i}", $"x@shop{i}.invalid", "Your plan renews soon", "Your monthly plan renews on January 12 for $5.00.")),
        ], 0);
        ui.Click(page + "Tab");
        ui.Click("ReadAgainButton");
        long started = Stopwatch.GetTimestamp();
        ui.SortBy("Name");
        TestContext.Current.TestOutputHelper?.WriteLine($"{page}: sorted and drawn in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
        ui.Shown.Should().Contain("Shop 1000");
        ui.All<TextBlock>().Count().Should().BeLessThan(300);

        ui.ScrollToEnd();
        ui.Shown.Should().Contain("Shop 3999");
        ui.All<TextBlock>().Count().Should().BeLessThan(300);
    });

    [Fact]
    public Task ASuspiciousSenderStandsOut() => TestApp.Run(() =>
    {
        using var ui = new MailHarness();
        ui.All<Border>().Count(b => b.Classes.Contains("card") && b.Classes.Contains("warn")).Should().Be(1);
        ui.Shown.Should().Contain("SUSPICIOUS");
    });

    [Fact]
    public Task WithoutAnAddressTheAccountsPageSaysWhatToDo() => TestApp.Run(() =>
    {
        using var ui = new MailHarness();
        ui.Click("AccountsTab");
        ui.Shown.Should().Contain("Save your old address in Settings");
    });

    [Fact]
    public Task AWrongAddressIsNotSavedAndAnEmptyOneIsForgotten() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old);
        ui.Click("SettingsTab");
        ui.Type("AddressBox", "nonsense");
        ui.Click("SaveAddressButton");
        ui.Shown.Should().Contain("That is not a mail address.");
        ui.SettingsText.Should().Contain(Old);
        ui.Named<TextBox>("AddressBox").Text = "";
        ui.Click("SaveAddressButton");
        ui.Shown.Should().Contain("Forgotten.");
        ui.SettingsText.Should().NotContain(Old);
    });

    [Fact]
    public Task AProblemIsShownWithoutQuotingTheMail() => TestApp.Run(() =>
    {
        using var ui = new MailHarness();
        ui.Read = _ => throw new InvalidOperationException("from someone@example.org");
        ui.Click("ReadAgainButton");
        ui.Shown.Should().Contain("InvalidOperationException").And.Contain("Nothing was read.").And.NotContain("someone@").And.NotContain("Acme Films");
        ui.Read = _ => throw new MailFileException("There is no folder with that name.");
        ui.Click("ReadAgainButton");
        ui.Shown.Should().Contain("There is no folder with that name.");
    });

    [Fact]
    public Task InAClaudeSessionNeitherMailNorSettingsAreRead() => TestApp.Run(() =>
    {
        using var ui = new MailHarness(Old, claude: true);
        ui.ReadFrom.Should().BeNull();
        ui.Shown.Should().Contain("Mail is not read in a Claude Code session.");
        ui.Click("SettingsTab");
        ui.Shown.Should().NotContain(Old);
    });

    [Fact]
    public Task Screens() => TestApp.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("LEAKFINDR_SHOTS") is not { Length: > 0 } folder)
            return;
        using var ui = new MailHarness(Old);
        foreach (string tab in new[] { "Subscriptions", "Junk", "Accounts", "Settings" })
        {
            ui.Click(tab + "Tab");
            ui.Save(Path.Combine(folder, "mail-" + tab.ToLowerInvariant() + ".png"));
        }
    });
}

/// <summary>The real App on Avalonia's headless platform (Avalonia.Headless.XUnit fails discovery on xunit.v3 4).</summary>
public static class TestApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action test) => Session.Value.Dispatch(test, TestContext.Current.CancellationToken);
}

/// <summary>The real window and the real settings file, with made-up mail.</summary>
internal sealed class MailHarness : IDisposable
{
    public const string Folder = "Z:/saved";

    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("LeakFindr.Mail.App.Tests");
    private readonly bool _claude;
    private readonly bool _sandboxed;
    private MailViewModel _model = null!;
    private MainWindow _window = null!;

    public MailHarness(string? savedAddress = null, bool claude = false, bool sandboxed = true)
    {
        if (savedAddress is not null)
            new MailSettingsStore(SettingsFile, _ => null).Save(new MailSettings(OldAddress: savedAddress));
        _claude = claude;
        _sandboxed = sandboxed;
        Open();
    }

    public Func<string, MailFolderContent> Read { get; set; } = _ => new MailFolderContent(
    [
        Mail("Acme Films", "x@acmefilms.invalid", "Your plan renews soon", "Your monthly plan renews on January 12 for $15.49."),
        Mail("Acme Films", "x@acmefilms.invalid", "Your plan renews today", "Pay $499.00 now.") with { SenderCheck = SenderCheck.Failed },
        Mail("Savings Bank", "x@savingsbank.invalid", "Your statement is ready", ""),
        Mail("Loud Deals", "x@louddeals.invalid", "Everything must go", "Unsubscribe") with { CanUnsubscribe = true, IsBulk = true },
        Mail("Friend", "friend@example.net", "Lunch?", ""),
    ], 0);

    public string? ReadFrom { get; private set; }

    public string SettingsText => File.ReadAllText(SettingsFile);

    private string SettingsFile => Path.Combine(_temp.FullName, "LeakFindrMail", "settings.json");

    public string Shown => string.Join("\n", All<Control>().Select(c => c switch
    {
        TextBlock { Inlines: { Count: > 0 } inlines } => inlines.Text,
        TextBlock text => text.Text,
        TextBox box => box.Text,
        _ => null,
    }));

    public IEnumerable<T> All<T>() where T : Control => _window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    public T Named<T>(string name) where T : Control =>
        All<T>().FirstOrDefault(c => c.Name == name) ?? throw new InvalidOperationException("Not shown: " + name);

    public void Click(string name) => Click(Named<Control>(name));

    /// <summary>A real click. Fails when something covers the control or it cannot be used.</summary>
    public void Click(Control control)
    {
        control.BringIntoView();
        Point at = default;
        // What is under the mouse is known only once it has been drawn, which another thread has a part in.
        bool isThere = SpinWait.SpinUntil(
            () =>
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _window)!.Value;
                return _window.InputHitTest(at) is Visual hit && (hit == control || control.IsVisualAncestorOf(hit));
            },
            TimeSpan.FromSeconds(3));
        if (!isThere)
            throw new InvalidOperationException(control.Name + " cannot be clicked");
        _window.MouseMove(at, RawInputModifiers.None);
        _window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
        _window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
        Settle();
    }

    public ComboBox Box(string label) => All<ComboBox>().Single(b => ((SortChoice)b.DataContext!).Label == label);

    public void SortBy(string name) => Choose("Sort by", name);

    public void Choose(string label, string name)
    {
        Box(label).SelectedItem = name;
        Settle();
    }

    /// <summary>Reads again. The action runs in the meantime, and has to let the reading end.</summary>
    public void WhileReading(Action action)
    {
        _model.ReadAgainCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        action();
        Settle();
    }

    /// <summary>More than once: how long a list is gets clear only while its rows are made.</summary>
    public void ScrollToEnd()
    {
        ScrollViewer page = All<ScrollViewer>().MaxBy(s => s.Extent.Height)!;
        for (int i = 0; i < 5; i++)
        {
            page.ScrollToEnd();
            Settle();
        }
    }

    public void Type(string box, string text)
    {
        Click(box);
        Named<TextBox>(box).SelectAll();
        _window.KeyTextInput(text);
        Settle();
    }

    /// <summary>Closes the window and opens a new one, as the next time it is used.</summary>
    public void Reopen()
    {
        _window.Close();
        ReadFrom = null;
        Open();
    }

    public void Save(string file)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        using WriteableBitmap frame = _window.CaptureRenderedFrame()!;
        frame.Save(file, PngBitmapEncoderOptions.Default);
    }

    public void Dispose()
    {
        _window.Close();
        Dispatcher.UIThread.RunJobs();
        _temp.Delete(recursive: true);
    }

    private void Open()
    {
        var store = new MailSettingsStore(SettingsFile, _ => _claude ? "1" : null);
        _model = new MailViewModel(
            _sandboxed, [Folder], store, (places, _) => { ReadFrom = places.Single(); return Read(ReadFrom); }, () => new DateOnly(2026, 12, 29));
        _window = new MainWindow { DataContext = _model };
        _window.Show();
        Task started = _model.StartAsync();
        Settle();
        started.IsCompletedSuccessfully.Should().BeTrue();
    }

    private void Settle()
    {
        long started = Stopwatch.GetTimestamp();
        Dispatcher.UIThread.RunJobs();
        while (_model.IsReading)
        {
            if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The window did not settle.");
            Thread.Sleep(5);
            Dispatcher.UIThread.RunJobs();
        }
        Dispatcher.UIThread.RunJobs();
    }

    public static MailMessage Mail(string name, string from, string subject, string text) =>
        new(name, from, ["old.me@example.org"], new DateTimeOffset(new DateTime(2026, 12, 20, 12, 0, 0)), subject, text,
            HasHeaders: true, CanUnsubscribe: false, IsBulk: false, SenderCheck.Passed);
}

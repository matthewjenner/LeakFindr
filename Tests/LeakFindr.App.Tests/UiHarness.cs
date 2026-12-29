using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LeakFindr.App.ViewModels;
using LeakFindr.App.Views;
using LeakFindr.Core;
using LeakFindr.Tests;

namespace LeakFindr.App.Tests;

/// <summary>The real App on Avalonia's headless platform (Avalonia.Headless.XUnit fails discovery on xunit.v3 4).</summary>
public static class TestApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action test) => Session.Value.Dispatch(test, TestContext.Current.CancellationToken);
}

/// <summary>The real window on fake services, driven with the mouse and keyboard as a person would.</summary>
internal sealed class UiHarness : IDisposable
{
    public UiHarness(bool liveAllowed = true)
    {
        Model = new MainWindowViewModel(
            live => !live ? Sandbox.Services : liveAllowed ? Live.Services : throw new LiveModeBlockedException(), Files);
        Window = new MainWindow { DataContext = Model };
        Window.Show();
        Settle();
    }

    public FakeWorld Sandbox { get; } = new();
    public FakeWorld Live { get; } = new(live: true);
    public FakePicker Files { get; } = new();
    public MainWindowViewModel Model { get; }
    public MainWindow Window { get; }

    /// <summary>Everything the window shows at this moment.</summary>
    public string Shown => string.Join("\n", Window.GetVisualDescendants().Where(v => v.IsEffectivelyVisible).Select(v => v switch
    {
        TextBlock text => text.Text,
        TextBox box => box.Text,
        _ => null,
    }).Append(Window.Title));

    public void Open(string tab) => Click(tab + "Tab");

    public void Click(string name) => Click(Named<Control>(name));

    /// <summary>A real click. Fails when something covers the control or it cannot be used.</summary>
    public void Click(Control control)
    {
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        // What is under the mouse is known only once a frame has been drawn.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        Point at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)
            ?? throw new InvalidOperationException(control.Name + " is not in the window");
        var hit = Window.InputHitTest(at) as Visual;
        if (hit is null || (hit != control && !control.IsVisualAncestorOf(hit)))
            throw new InvalidOperationException(control.Name + " cannot be clicked");
        Window.MouseMove(at, RawInputModifiers.None);
        Window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
        Window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
        Settle();
    }

    public void Type(string box, string text)
    {
        Click(box);
        Named<TextBox>(box).SelectAll();
        Window.KeyTextInput(text);
        Settle();
    }

    public void Press(PhysicalKey key)
    {
        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle();
    }

    /// <summary>Waits until nothing runs, or an answer is needed.</summary>
    public void Settle() => Until(() => !Model.Desk.IsBusy);

    public void Until(Func<bool> reached)
    {
        long started = Stopwatch.GetTimestamp();
        Dispatcher.UIThread.RunJobs();
        while (!reached())
        {
            if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(10))
                throw new TimeoutException("The window did not settle.");
            Thread.Sleep(5);
            Dispatcher.UIThread.RunJobs();
        }
        Dispatcher.UIThread.RunJobs();
    }

    public T Named<T>(string name) where T : Control =>
        Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible)
        ?? throw new InvalidOperationException("Not shown: " + name);

    public bool IsShown(string name) =>
        Window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);

    public Button InRow(string buttonClass) =>
        Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains(buttonClass) && b.IsEffectivelyVisible);

    /// <summary>Connects a bank through the window.</summary>
    public void Connect()
    {
        Open("Settings");
        Click("ConnectButton");
        Click("YesButton");
    }

    /// <summary>No canary on screen, nor in anything a view could bind to.</summary>
    public void AssertNoCanary()
    {
        Canary.AssertAbsent(Shown);
        var texts = new List<string>();
        Collect(Model, texts, []);
        texts.Should().NotBeEmpty();
        Canary.AssertAbsent(string.Join("\n", texts));
    }

    private static void Collect(object? value, List<string> texts, HashSet<object> seen)
    {
        if (value is string text)
        {
            texts.Add(text);
            return;
        }
        if (value is null || !seen.Add(value))
            return;
        if (value is IEnumerable items)
        {
            foreach (object? item in items)
                Collect(item, texts, seen);
            return;
        }
        if (value.GetType().Namespace?.StartsWith("LeakFindr", StringComparison.Ordinal) != true)
            return;
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (PropertyInfo property in value.GetType().GetProperties(all).Where(p => p.GetIndexParameters().Length == 0))
            Collect(property.GetValue(value), texts, seen);
    }

    public void Dispose()
    {
        Window.Close();
        Dispatcher.UIThread.RunJobs();
    }
}

internal sealed class FakePicker : IFilePicker
{
    public string? Statement { get; set; }

    public string? ExportTo { get; set; }

    public int Asked { get; private set; }

    public Task<string?> PickStatementAsync()
    {
        Asked++;
        return Task.FromResult(Statement);
    }

    public Task<string?> PickExportAsync()
    {
        Asked++;
        return Task.FromResult(ExportTo);
    }
}

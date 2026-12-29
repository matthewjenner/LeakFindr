using CommunityToolkit.Mvvm.ComponentModel;
using LeakFindr.Core.Redaction;

namespace LeakFindr.App.ViewModels;

/// <summary>
/// What the whole window shares: the one thing that is running, the question that is open, and the last message.
/// Only one thing runs at a time, so two never change the data at once.
/// </summary>
internal sealed partial class Desk : ObservableObject
{
    private CancellationTokenSource? _stop;

    /// <summary>What is running, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree), nameof(IsBusy))]
    public partial string? Busy { get; private set; }

    [ObservableProperty]
    public partial bool CanStop { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree), nameof(IsBusy))]
    public partial Question? Question { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>The pages can be used.</summary>
    public bool IsFree => Busy is null && Question is null;

    /// <summary>Something is running that is not waiting for an answer.</summary>
    public bool IsBusy => Busy is not null && Question is null;

    /// <summary>The window must stay open: closing it now could lose the only copy of a new connection's token.</summary>
    public bool MustFinish { get; private set; }

    /// <summary>Raised when something has run, so that the pages show the data as it is now.</summary>
    public event Action? Finished;

    /// <summary>Runs one thing at a time. Whatever goes wrong is shown, redacted, and nothing gets past this.</summary>
    public async Task RunAsync(string what, Func<CancellationToken, Task> work)
    {
        if (Busy is not null)
            return;
        ClearMessages();
        using var stop = new CancellationTokenSource();
        _stop = stop;
        CanStop = true;
        Busy = what;
        try
        {
            await work(stop.Token);
        }
        catch (OperationCanceledException)
        {
            Notice = "Stopped.";
        }
        catch (Exception error)
        {
            ShowProblem(error);
        }
        finally
        {
            _stop = null;
            MustFinish = false;
            Busy = null;
        }
        Finished?.Invoke();
    }

    /// <summary>From here on the running work can be neither stopped nor closed.</summary>
    public void Protect(string what)
    {
        MustFinish = true;
        CanStop = false;
        Busy = what;
    }

    public async Task<bool> AskAsync(Question question)
    {
        Question = question;
        try
        {
            return await question.Answer;
        }
        finally
        {
            Question = null;
        }
    }

    public void Stop() => _stop?.Cancel();

    public void Say(string notice) => Notice = notice;

    public void Warn(string problem) => Problem = problem;

    public void ShowProblem(Exception error) => Problem = SafeError.ForUser(error);

    public void ClearMessages()
    {
        Notice = null;
        Problem = null;
    }
}

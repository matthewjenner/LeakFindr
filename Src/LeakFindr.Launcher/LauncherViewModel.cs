using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace LeakFindr.Launcher;

/// <summary>One program at a time: the first has ended before the other can start.</summary>
internal sealed partial class LauncherViewModel(IPrograms programs) : ObservableObject
{
    private const string Choose = "Only one is open at a time.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree))]
    public partial bool IsRunning { get; private set; }

    public bool IsFree => !IsRunning;

    [ObservableProperty]
    public partial string Status { get; private set; } = Choose;

    [RelayCommand]
    private Task OpenBankAsync() => OpenAsync(LaunchedProgram.Bank, "the bank app");

    [RelayCommand]
    private Task OpenMailAsync() => OpenAsync(LaunchedProgram.Mail, "the mail program");

    private async Task OpenAsync(LaunchedProgram program, string name)
    {
        if (IsRunning)
            return;
        // It may have been started some other way, or by a launcher that was closed since.
        if (programs.AnyIsOpen)
        {
            Status = "One of them is still open. Close it first.";
            return;
        }
        IsRunning = true;
        Status = $"Close {name} to choose again.";
        try
        {
            Status = await programs.RunAsync(program) ? Choose : $"Could not start {name}.";
        }
        finally
        {
            IsRunning = false;
        }
    }
}

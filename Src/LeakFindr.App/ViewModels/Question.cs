using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LeakFindr.Core.Services;

namespace LeakFindr.App.ViewModels;

/// <summary>Something only the person can decide. Nothing happens unless they click yes.</summary>
internal sealed partial class Question(string title, string text, string yes) : ObservableObject
{
    // Not run inline: the answer's click must be over before what it started goes on.
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Title { get; } = title;

    public string Text { get; } = text;

    public string Yes { get; } = yes;

    public string No { get; init; } = "Cancel";

    /// <summary>Shown so that it cannot be missed.</summary>
    public string? Warning { get; init; }

    public IReadOnlyList<AccountView> Accounts { get; init; } = [];

    /// <summary>When set, yes is possible only once this is ticked.</summary>
    public string? MustTick { get; init; }

    /// <summary>When set, yes is possible only once this word is typed.</summary>
    public string? MustType { get; init; }

    public string? TypeHint => MustType is null ? null : $"Type {MustType} to go ahead:";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial bool Ticked { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial string? Typed { get; set; }

    public Task<bool> Answer => _answer.Task;

    private bool CanAccept => (MustTick is null || Ticked) && (MustType is null || Typed?.Trim() == MustType);

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private void Accept() => _answer.TrySetResult(true);

    [RelayCommand]
    private void Decline() => _answer.TrySetResult(false);
}

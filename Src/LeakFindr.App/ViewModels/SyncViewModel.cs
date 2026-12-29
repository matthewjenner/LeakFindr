using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LeakFindr.Core.Services;

namespace LeakFindr.App.ViewModels;

internal sealed record SyncRow(string Institution, string Changed, string Removed, string Result);

/// <summary>Fetches transactions and says how it went at each bank.</summary>
internal sealed partial class SyncViewModel(AppServices services, Desk desk) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults))]
    public partial IReadOnlyList<SyncRow> Results { get; private set; } = [];

    public bool HasResults => Results.Count > 0;

    [RelayCommand]
    private Task Sync() => FetchAsync(everything: false);

    [RelayCommand]
    private Task SyncEverything() => FetchAsync(everything: true);

    private Task FetchAsync(bool everything) => desk.RunAsync("Fetching transactions...", async stop =>
    {
        Results = [];
        IReadOnlyList<SyncResult> results = await services.Sync.SyncAsync(everything, stop);
        Results = [.. results.Select(r => new SyncRow(
            r.Institution, r.Changed.ToString(CultureInfo.InvariantCulture), r.Removed.ToString(CultureInfo.InvariantCulture), Describe(r)))];
        if (results.Count == 0)
            desk.Say("There are no connections yet. Connect a bank in Settings first.");
        else if (results.Any(r => r.State is SyncState.NeedsReconnect or SyncState.Failed))
            desk.Warn("Not every bank could be read. See the results below.");
    });

    private static string Describe(SyncResult result) => result.State switch
    {
        SyncState.Done => "Up to date",
        SyncState.StillPreparing => "Plaid is still collecting older transactions: sync again in a few minutes",
        SyncState.NeedsReconnect => "The bank wants you to sign in again: use Reconnect in Settings",
        _ => result.Problem ?? "Failed",
    };
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace LeakFindr.Mail.App;

/// <summary>One line in the list of subscriptions or junk.</summary>
internal sealed record FoundRow(string Name, string From, string Facts, string Advice, bool IsSuspicious);

/// <summary>One account to move. The tick helps to keep one's place today: it is gone when the window closes.</summary>
internal sealed partial class AccountRow(AccountFound account, Action ticked) : ObservableObject
{
    public string Name => account.Name;
    public string From => account.From;
    public string Facts => FindingText.Describe(account);

    [ObservableProperty]
    public partial bool Done { get; set; }

    partial void OnDoneChanged(bool value) => ticked();
}

internal sealed record AccountGroup(string Title, IReadOnlyList<AccountRow> Accounts);

/// <summary>The whole window. The folder and the address are remembered, and nothing else.</summary>
internal sealed partial class MailViewModel(
    MailSettingsStore store, Func<string, CancellationToken, MailFolderContent> read, IFolderPicker picker, Func<DateOnly> today) : ObservableObject
{
    public const int SettingsPage = 3;

    private MailSettings _saved = new();
    private CancellationTokenSource? _stop;

    [ObservableProperty]
    public partial int Page { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree))]
    public partial bool IsReading { get; private set; }

    public bool IsFree => !IsReading;

    /// <summary>What was read, or what to do first.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<FoundRow> Subscriptions { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<FoundRow> Junk { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AccountGroup> Accounts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AccountFound> Moved { get; private set; } = [];

    /// <summary>How far along the accounts are.</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    [NotifyCanExecuteChangedFor(nameof(ReadAgainCommand))]
    public partial string? Folder { get; private set; }

    public string FolderText => Folder ?? "None chosen yet";

    /// <summary>What is in the box, saved or not.</summary>
    [ObservableProperty]
    public partial string OldAddress { get; set; } = "";

    [ObservableProperty]
    public partial string? AddressNote { get; private set; }

    private bool HasFolder => Folder is not null;

    /// <summary>Takes up where the last time left off: the saved folder is read right away.</summary>
    public async Task StartAsync()
    {
        try
        {
            _saved = store.Load();
        }
        catch (MailFileException error)
        {
            ShowProblem(error);
            return;
        }
        Folder = _saved.Folder;
        OldAddress = _saved.OldAddress ?? "";
        if (Folder is null)
        {
            Status = "Choose the folder with your saved messages.";
            Page = SettingsPage;
            return;
        }
        await ReadAsync();
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        if (await picker.PickAsync() is not { } folder || !Save(_saved with { Folder = folder }))
            return;
        Folder = folder;
        await ReadAsync();
    }

    [RelayCommand]
    private async Task SaveAddressAsync()
    {
        string typed = OldAddress.Trim();
        if (typed.Length > 0 && !MailSettings.IsAddress(typed))
        {
            AddressNote = "That is not a mail address.";
            return;
        }
        if (!Save(_saved with { OldAddress = typed.Length > 0 ? typed : null }))
            return;
        OldAddress = typed;
        AddressNote = typed.Length > 0 ? "Saved. You will not be asked again." : "Forgotten.";
        if (HasFolder)
            await ReadAsync();
    }

    [RelayCommand(CanExecute = nameof(HasFolder))]
    private Task ReadAgainAsync() => ReadAsync();

    [RelayCommand]
    private void Dismiss() => Problem = null;

    public void ShowProblem(Exception error) => Problem = FindingText.Problem(error);

    /// <summary>For when the window closes.</summary>
    public void Stop() => _stop?.Cancel();

    private bool Save(MailSettings settings)
    {
        try
        {
            store.Save(settings);
            _saved = settings;
            return true;
        }
        catch (MailFileException error)
        {
            ShowProblem(error);
            return false;
        }
    }

    private async Task ReadAsync()
    {
        if (IsReading || Folder is not { } folder)
            return;
        Problem = null;
        IsReading = true;
        Status = "Reading your messages...";
        using var stop = new CancellationTokenSource();
        _stop = stop;
        try
        {
            string? oldAddress = _saved.OldAddress;
            (MailFolderContent content, Findings found) = await Task.Run(
                () =>
                {
                    MailFolderContent all = read(folder, stop.Token);
                    return (all, Findings.From(all.Messages, oldAddress, today(), stop.Token));
                },
                stop.Token);
            Show(content, found);
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped.";
        }
        catch (Exception error)
        {
            Show(new MailFolderContent([], 0), new Findings([], [], [], []));
            Status = "Nothing was read.";
            ShowProblem(error);
        }
        finally
        {
            _stop = null;
            IsReading = false;
        }
    }

    private void Show(MailFolderContent content, Findings found)
    {
        Status = content.Messages.Count == 0
            ? "There are no saved messages in that folder."
            : $"{content.Messages.Count} {(content.Messages.Count == 1 ? "message" : "messages")} read";
        if (content.Unreadable > 0)
            Status += $", {content.Unreadable} could not be read";
        Subscriptions =
            [.. found.Subscriptions.Select(s => new FoundRow(s.Name, s.From, FindingText.Describe(s), FindingText.Why(s), s.Doubt != Doubt.None))];
        Junk = [.. found.Junk.Select(j => new FoundRow(j.Name, j.From, FindingText.Describe(j), FindingText.Advice(j), j.Doubt != Doubt.None))];
        Accounts =
        [
            .. found.Accounts.GroupBy(a => a.Priority)
                .Select(g => new AccountGroup(FindingText.Describe(g.Key), [.. g.Select(a => new AccountRow(a, CountDone))])),
        ];
        Moved = found.Moved;
        CountDone();
    }

    private void CountDone()
    {
        int all = Accounts.Sum(g => g.Accounts.Count), done = Accounts.Sum(g => g.Accounts.Count(a => a.Done));
        Progress = _saved.OldAddress is null ? "Save your old address in Settings to see which accounts still use it."
            : all == 0 ? "No account in these messages still uses your old address."
            : done == 0 ? $"{all} to move. Five at a time is plenty."
            : $"{done} of {all} ticked.";
    }
}

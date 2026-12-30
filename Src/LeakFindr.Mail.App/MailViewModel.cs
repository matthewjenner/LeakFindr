using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace LeakFindr.Mail.App;

/// <summary>One line in the list of subscriptions.</summary>
internal sealed record FoundRow(string Name, string From, string Facts, string Advice, bool IsSuspicious);

/// <summary>One sender of junk. The tick is gone when the window closes, and nothing is sent.</summary>
internal sealed partial class JunkRow(JunkFound junk, Action ticked) : ObservableObject
{
    public JunkFound Junk => junk;
    public string Name => junk.Name;
    public string From => junk.From;
    public string Facts => FindingText.Describe(junk);
    public string Advice => FindingText.Advice(junk);
    public bool IsSuspicious => junk.Doubt != Doubt.None;
    public bool CanBeChosen => junk.CanBeChosen;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value) => ticked();
}

/// <summary>One account to move. The tick helps to keep one's place today: it is gone when the window closes.</summary>
internal sealed partial class AccountRow(AccountFound account, Action ticked) : ObservableObject
{
    public AccountFound Account => account;
    public string Name => account.Name;
    public string From => account.From;
    public string Facts => FindingText.Describe(account);

    [ObservableProperty]
    public partial bool Done { get; set; }

    partial void OnDoneChanged(bool value) => ticked();
}

internal sealed record AccountGroup(string Title, IReadOnlyList<AccountRow> Accounts);

/// <summary>The whole window. Only the old address and the choices above the lists are remembered.</summary>
/// <param name="sandboxed">Without the sandbox nothing is read or saved, and nothing can be used.</param>
/// <param name="places">The mailbox files, or the one folder, that the launcher lets this program read.</param>
internal sealed partial class MailViewModel(
    bool sandboxed,
    IReadOnlyList<string> places,
    MailSettingsStore store,
    Func<IReadOnlyList<string>, CancellationToken, MailFolderContent> read,
    Func<DateOnly> today) : ObservableObject
{
    private MailSettings _saved = new();
    private CancellationTokenSource? _stop;
    private Findings _found = new([], [], [], []);
    // Kept when a list is sorted anew, and the ticks with them.
    private Dictionary<AccountFound, AccountRow> _accountRows = [];
    private Dictionary<JunkFound, JunkRow> _junkRows = [];

    public SortChoice SubscriptionSort => field ??= new("Sort by", "Subscriptions", [.. Orders.Subscriptions.Select(o => o.Name)], ListAndRemember);

    public SortChoice JunkSort => field ??= new("Sort by", "Junk", [.. Orders.Junk.Select(o => o.Name)], ListAndRemember);

    public SortChoice AccountSort => field ??= new("Sort by", "Accounts", [.. Orders.Accounts.Select(o => o.Name)], ListAndRemember);

    /// <summary>The same for all lists.</summary>
    public SortChoice PeriodChoice => field ??= new("Last mail", "Period", [.. Period.All.Select(p => p.Name)], ListAndRemember, Period.Usual);

    private SortChoice[] Choices => [SubscriptionSort, JunkSort, AccountSort, PeriodChoice];

    [ObservableProperty]
    public partial int Page { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree))]
    public partial bool IsReading { get; private set; }

    public bool IsFree => sandboxed && !IsReading;

    /// <summary>What was read, or what to do first.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<FoundRow> Subscriptions { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<JunkRow> Junk { get; private set; } = [];

    /// <summary>What the period leaves out of each list, or null.</summary>
    [ObservableProperty]
    public partial string? OlderSubscriptions { get; private set; }

    [ObservableProperty]
    public partial string? OlderJunk { get; private set; }

    [ObservableProperty]
    public partial string? OlderAccounts { get; private set; }

    /// <summary>How the senders of junk can be unsubscribed from.</summary>
    [ObservableProperty]
    public partial string Ways { get; private set; } = "";

    [ObservableProperty]
    public partial string Chosen { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<AccountGroup> Accounts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AccountFound> Moved { get; private set; } = [];

    /// <summary>How far along the accounts are.</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    public string PlacesText => sandboxed && places.Count > 0 ? string.Join("\n", places) : "None";

    /// <summary>What is in the box, saved or not.</summary>
    [ObservableProperty]
    public partial string OldAddress { get; set; } = "";

    [ObservableProperty]
    public partial string? AddressNote { get; private set; }

    /// <summary>Reads the mail right away.</summary>
    public async Task StartAsync()
    {
        if (!sandboxed || places.Count == 0)
        {
            Problem = "Open Mail with the launcher. Only then does Windows keep it off the network and out of your other files.";
            return;
        }
        try
        {
            _saved = store.Load();
        }
        catch (MailFileException error)
        {
            ShowProblem(error);
            return;
        }
        OldAddress = _saved.OldAddress ?? "";
        foreach (SortChoice choice in Choices)
            choice.Restore(_saved.Sorting?.GetValueOrDefault(choice.List));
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
        await ReadAsync();
    }

    [RelayCommand]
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
        if (!IsFree || places.Count == 0)
            return;
        Problem = null;
        IsReading = true;
        Status = "Reading your messages. A large mailbox can take a few minutes.";
        using var stop = new CancellationTokenSource();
        _stop = stop;
        try
        {
            string? oldAddress = _saved.OldAddress;
            (MailFolderContent content, Findings found) = await Task.Run(
                () =>
                {
                    MailFolderContent all = read(places, stop.Token);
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
            ? "There are no messages there."
            : $"{content.Messages.Count} {(content.Messages.Count == 1 ? "message" : "messages")} read";
        if (content.Unreadable > 0)
            Status += $", {content.Unreadable} could not be read";
        if (content.LeftOut > 0)
            Status += $", {content.LeftOut} deleted, junk, sent or draft left out";
        _found = found;
        _accountRows = found.Accounts.Distinct().ToDictionary(a => a, a => new AccountRow(a, CountDone));
        _junkRows = found.Junk.Distinct().ToDictionary(j => j, j => new JunkRow(j, CountChosen));
        List();
    }

    /// <summary>Fills the lists with what is in the period, sorted as chosen.</summary>
    private void List()
    {
        Period period = Period.All[PeriodChoice.Index];
        DateOnly now = today();
        SubscriptionFound[] subscriptions = [.. _found.Subscriptions.Where(s => period.Has(s.LastMail, now))];
        JunkFound[] junk = [.. _junkRows.Keys.Where(j => period.Has(j.LastMail, now))];
        AccountFound[] accounts = [.. _accountRows.Keys.Where(a => period.Has(a.LastMail, now))];
        Subscriptions =
        [
            .. Orders.Subscriptions[SubscriptionSort.Index].Sort(subscriptions)
                .Select(s => new FoundRow(s.Name, s.From, FindingText.Describe(s), FindingText.Why(s), s.Doubt != Doubt.None)),
        ];
        Junk = [.. Orders.Junk[JunkSort.Index].Sort(junk).Select(j => _junkRows[j])];
        Accounts =
        [
            .. accounts.GroupBy(a => a.Priority).OrderBy(g => g.Key)
                .Select(g => new AccountGroup(FindingText.Describe(g.Key), [.. Orders.Accounts[AccountSort.Index].Sort(g).Select(a => _accountRows[a])])),
        ];
        Moved = [.. _found.Moved.Where(a => period.Has(a.LastMail, now))];
        OlderSubscriptions = FindingText.Older(_found.Subscriptions.Count - subscriptions.Length);
        OlderJunk = FindingText.Older(_junkRows.Count - junk.Length);
        OlderAccounts = FindingText.Older(_accountRows.Count - accounts.Length);
        Ways = FindingText.Ways(junk);
        CountDone();
        CountChosen();
    }

    private void ListAndRemember()
    {
        List();
        Save(_saved with { Sorting = Choices.ToDictionary(c => c.List, c => c.Chosen!) });
    }

    /// <summary>Of those in the list: a tick that cannot be seen does not count.</summary>
    private void CountChosen() => Chosen = FindingText.Chosen([.. Junk.Where(r => r.IsChosen).Select(r => r.Junk)]);

    private void CountDone()
    {
        int all = Accounts.Sum(g => g.Accounts.Count), done = Accounts.Sum(g => g.Accounts.Count(a => a.Done));
        Progress = _saved.OldAddress is null ? "Save your old address in Settings to see which accounts still use it."
            : all == 0 ? "No account in these messages still uses your old address."
            : done == 0 ? $"{all} to move. Five at a time is plenty."
            : $"{done} of {all} ticked.";
    }
}

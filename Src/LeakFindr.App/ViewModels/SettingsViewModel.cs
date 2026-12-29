using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LeakFindr.Core;
using LeakFindr.Core.Files;
using LeakFindr.Core.Reports;
using LeakFindr.Core.Services;

namespace LeakFindr.App.ViewModels;

/// <summary>Something that can be disconnected: a bank login or an imported account.</summary>
internal sealed record ConnectionRow(RemovableView Item, string Detail, bool NeedsReconnect)
{
    public string Name => Item.Name;

    public bool CanReconnect => !Item.Imported;
}

/// <summary>Keys, connections, files and removal. Everything that costs or deletes something asks first.</summary>
internal sealed partial class SettingsViewModel(AppServices services, Desk desk, IFilePicker files) : ObservableObject
{
    private const string WipeWord = "wipe";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnections))]
    public partial IReadOnlyList<ConnectionRow> Connections { get; private set; } = [];

    public bool HasConnections => Connections.Count > 0;

    /// <summary>Plaid's trial limit, which there is only for live connections.</summary>
    public bool HasBudget => services.Budget.Applies;

    [ObservableProperty]
    public partial string Budget { get; private set; } = "";

    [ObservableProperty]
    public partial string? UsedOnDashboard { get; set; }

    [ObservableProperty]
    public partial string? ImportName { get; set; } = ImportService.DefaultAccount;

    public void Load()
    {
        Budget = HasBudget ? services.Budget.Describe() : "The sandbox has no limit on connections.";
        Dictionary<string, ConnectionView> banks = services.Accounts.Connections().ToDictionary(c => c.Id);
        Connections = [.. services.Accounts.Removable().Select(item => banks.TryGetValue(item.Id, out ConnectionView? bank)
            ? new ConnectionRow(item, Describe(bank), bank.NeedsReconnect)
            : new ConnectionRow(item, "Imported from a file", NeedsReconnect: false))];
    }

    /// <summary>Stores the typed keys and checks them. The characters are zeroed, whatever happens.</summary>
    public async Task SaveKeysAsync(char[] clientId, char[] secret)
    {
        try
        {
            await desk.RunAsync("Checking the keys with Plaid...", async stop =>
            {
                services.Setup.Save(clientId, secret);
                await services.Setup.VerifyAsync(stop);
                desk.Say("Plaid accepts the keys. They are stored in the Windows credential store.");
            });
        }
        finally
        {
            // Save has done this already, unless it never ran.
            Array.Clear(clientId);
            Array.Clear(secret);
        }
    }

    [RelayCommand]
    private Task Connect() => desk.RunAsync("Finish signing in on Plaid's page in your browser...", async stop =>
    {
        using PendingConnection? pending = await services.Connect.LinkAsync(stop);
        if (pending is null)
        {
            desk.Say("The page was closed before finishing. Nothing was used up.");
            return;
        }
        var question = new Question(
            $"Keep {pending.Institution}?",
            HasBudget
                ? $"This uses 1 of your {services.Budget.Remaining} remaining trial connections, for good. These accounts were linked:"
                : "These accounts were linked:",
            "Keep it")
        {
            No = "Don't keep it",
            Accounts = pending.Accounts,
            Warning = pending.AlreadyConnected
                ? $"{pending.Institution} is already connected. If that connection stopped working, choose \"Don't keep it\" and use Reconnect instead."
                : null,
            MustTick = pending.AlreadyConnected ? "This is a different login at the same bank" : null,
        };
        if (!await desk.AskAsync(question))
        {
            desk.Say("Not kept. Nothing was used up.");
            return;
        }
        desk.Protect("Storing the connection. Please leave the window open...");
        await services.Connect.KeepAsync(pending, secondLogin: question.Ticked, CancellationToken.None);
        desk.Say($"Connected {pending.Institution}. Sync to fetch its transactions.");
    });

    [RelayCommand]
    private Task Reconnect(ConnectionRow row) => desk.RunAsync("Finish signing in on Plaid's page in your browser...", async stop =>
        desk.Say(await services.Connect.ReconnectAsync(row.Item.Id, stop)
            ? $"Reconnected {row.Name}. No new connection was used."
            : "The page was closed before finishing."));

    [RelayCommand]
    private Task Disconnect(ConnectionRow row) => desk.RunAsync("Disconnecting...", async stop =>
    {
        bool imported = row.Item.Imported;
        var question = new Question(
            $"Remove {row.Name}?",
            "Its accounts and transactions are deleted from this computer" + (imported ? "." : ", and Plaid's access ends."),
            "Remove it")
        {
            Warning = !imported && HasBudget
                ? "This does not give a trial connection back: connecting again would use another. If the bank only wants you to sign in again, use Reconnect."
                : null,
        };
        desk.Say(await desk.AskAsync(question)
            ? (await services.Removal.DisconnectAsync(row.Item.Id, stop)).Describe()
            : "Nothing was removed.");
    });

    [RelayCommand]
    private Task CorrectCount() => desk.RunAsync("Correcting the count...", _ =>
    {
        if (!int.TryParse(UsedOnDashboard, NumberStyles.None, CultureInfo.InvariantCulture, out int used))
            throw new LeakFindrException("Enter the number of connections that Plaid's dashboard shows as used.");
        services.Budget.Correct(used);
        UsedOnDashboard = null;
        desk.Say("The count was corrected.");
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task Import() => desk.RunAsync("Importing...", async _ =>
    {
        if (await files.PickStatementAsync() is not { } path)
            return;
        ImportResult result = services.Import.Import(path, ImportName ?? "");
        desk.Say($"{result.Account}: {result.Added} transactions added, {result.AlreadyThere} were already there. "
            + "The file itself is not encrypted: delete it if you no longer need it.");
    });

    [RelayCommand]
    private Task Export() => desk.RunAsync("Exporting...", async _ =>
    {
        bool accepted = await desk.AskAsync(new Question(
            "Export your transactions?", "Everything on file from the last two years is written to one CSV file.", "Export anyway")
        {
            Warning = ExportService.Warning,
        });
        if (!accepted || await files.PickExportAsync() is not { } path)
        {
            desk.Say("Nothing was exported.");
            return;
        }
        ExportResult result = services.Export.Export(path, ReportService.MaxDays, accepted);
        desk.Say($"Exported {result.Rows} transactions to {result.Path}");
    });

    [RelayCommand]
    private Task Wipe() => desk.RunAsync("Ending access and deleting everything...", async stop =>
    {
        var question = new Question(
            "Delete everything?",
            "This ends Plaid's access to every connection, then deletes all transactions and all stored keys. It cannot be undone.",
            "Delete everything")
        {
            MustType = WipeWord,
            Warning = HasBudget ? "Trial connections are not given back: connecting the same banks again would use new ones." : null,
        };
        if (!await desk.AskAsync(question))
        {
            desk.Say("Nothing was removed.");
            return;
        }
        WipeResult result = await services.Removal.WipeAsync(stop);
        string removed = string.Join("\n", result.Removed.Select(r => r.Describe()));
        if (removed.Length > 0)
            removed += "\n";
        if (result.Complete)
            desk.Say(removed + $"Deleted the data file and {result.SecretsDeleted} stored keys."
                + (HasBudget ? " Only the count of used trial connections was kept." : ""));
        else
            desk.Warn(removed + "These could not be ended at Plaid, so they and the keys were kept. Try again:\n"
                + string.Join("\n", result.NotRevoked));
    });

    private static string Describe(ConnectionView bank)
    {
        string connected = $"{bank.Accounts} accounts, connected {ReportText.Day(DateOnly.FromDateTime(bank.ConnectedAt.LocalDateTime))}";
        return bank.NeedsReconnect ? connected + ". The bank wants you to sign in again." : connected;
    }
}

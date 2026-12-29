using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LeakFindr.Core;
using LeakFindr.Core.Services;

namespace LeakFindr.App.ViewModels;

/// <summary>Opens the services for sandbox (false) or live (true).</summary>
internal delegate AppServices OpenServices(bool live);

/// <summary>Lets the person point at a file. Null when they change their mind.</summary>
internal interface IFilePicker
{
    Task<string?> PickStatementAsync();

    Task<string?> PickExportAsync();
}

/// <summary>
/// The window. It always starts in the sandbox; real accounts are shown only after they are asked for. Switching
/// replaces every page, so nothing of one mode is left in the other.
/// </summary>
internal sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly OpenServices _open;
    private readonly IFilePicker _files;

    public MainWindowViewModel(OpenServices open, IFilePicker files)
    {
        _open = open;
        _files = files;
        Desk.Finished += Refresh;
        Use(open(false));
    }

    public Desk Desk { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSandbox), nameof(Title))]
    public partial bool IsLive { get; private set; }

    public bool IsSandbox => !IsLive;

    public string Title => IsLive ? "LeakFindr - LIVE" : "LeakFindr - Sandbox";

    [ObservableProperty]
    public partial ReportViewModel Report { get; private set; }

    [ObservableProperty]
    public partial AccountsViewModel Accounts { get; private set; }

    [ObservableProperty]
    public partial SyncViewModel Sync { get; private set; }

    [ObservableProperty]
    public partial SettingsViewModel Settings { get; private set; }

    [RelayCommand]
    private void Stop() => Desk.Stop();

    [RelayCommand]
    private void Dismiss() => Desk.ClearMessages();

    [RelayCommand]
    private void SwitchMode()
    {
        if (!Desk.IsFree)
            return;
        Desk.ClearMessages();
        try
        {
            Use(_open(!IsLive));
        }
        catch (LeakFindrException error)
        {
            Desk.ShowProblem(error);
        }
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Report), nameof(Accounts), nameof(Sync), nameof(Settings))]
    private void Use(AppServices services)
    {
        // The mode the services really have, not the one that was asked for.
        IsLive = services.Mode == RunMode.Live;
        Report = new ReportViewModel(services, Desk);
        Accounts = new AccountsViewModel(services);
        Sync = new SyncViewModel(services, Desk);
        Settings = new SettingsViewModel(services, Desk, _files);
        Refresh();
    }

    private void Refresh()
    {
        try
        {
            Report.Load();
            Accounts.Load();
            Settings.Load();
        }
        catch (Exception error)
        {
            Desk.ShowProblem(error);
        }
    }
}

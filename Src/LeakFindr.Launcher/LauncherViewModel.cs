using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LeakFindr.Mail;

namespace LeakFindr.Launcher;

/// <summary>A mailbox to tick.</summary>
internal sealed partial class MailboxRow : ObservableObject
{
    private readonly Action _changed;

    public MailboxRow(Mailbox mailbox, Action changed)
    {
        Path = mailbox.Path;
        Name = mailbox.Name;
        IsChosen = mailbox.IsChosen;
        _changed = changed;
    }

    public string Path { get; }

    public string Name { get; }

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    // Not yet set while the row is made.
    partial void OnIsChosenChanged(bool value) => _changed?.Invoke();
}

/// <summary>One program at a time: the first has ended before the other can start.</summary>
internal sealed partial class LauncherViewModel : ObservableObject
{
    private const string Choose = "Only one is open at a time.";

    private readonly IPrograms _programs;
    private readonly IMailAccess _mail;
    private readonly IFolderPicker _picker;

    public LauncherViewModel(IPrograms programs, IMailAccess mail, IFolderPicker picker)
    {
        _programs = programs;
        _mail = mail;
        _picker = picker;
        try
        {
            Folder = mail.Folder;
            Mailboxes = [.. mail.Mailboxes.Select(m => new MailboxRow(m, ChooseMailboxes))];
        }
        catch (MailFileException error)
        {
            Status = error.Message;
        }
    }

    public IReadOnlyList<MailboxRow> Mailboxes { get; } = [];

    public bool HasMailboxes => Mailboxes.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree))]
    public partial bool IsRunning { get; private set; }

    public bool IsFree => !IsRunning;

    [ObservableProperty]
    public partial string Status { get; private set; } = Choose;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    public partial string? Folder { get; private set; }

    public string FolderText => Folder ?? "None chosen yet";

    [RelayCommand]
    private Task OpenBankAsync() => OpenAsync(LaunchedProgram.Bank, "the bank app");

    [RelayCommand]
    private async Task OpenMailAsync()
    {
        if (IsFree && (Mailboxes.Any(m => m.IsChosen) || Folder is not null || await PickAsync()))
            await OpenAsync(LaunchedProgram.Mail, "the mail program");
    }

    [RelayCommand]
    private Task ChooseFolderAsync() => PickAsync();

    private void ChooseMailboxes()
    {
        try
        {
            _mail.Choose([.. Mailboxes.Where(m => m.IsChosen).Select(m => m.Path)]);
            Status = Choose;
        }
        catch (MailFileException error)
        {
            Status = error.Message;
        }
    }

    private async Task<bool> PickAsync()
    {
        if (await _picker.PickAsync() is not { } folder)
            return false;
        try
        {
            _mail.Use(folder);
            Status = Choose;
            return true;
        }
        catch (MailFileException error)
        {
            Status = error.Message;
            return false;
        }
        finally
        {
            ShowFolder();
        }
    }

    private void ShowFolder()
    {
        try
        {
            Folder = _mail.Folder;
        }
        catch (MailFileException error)
        {
            Status = error.Message;
        }
    }

    private async Task OpenAsync(LaunchedProgram program, string name)
    {
        if (IsRunning)
            return;
        // It may have been started some other way, or by a launcher that was closed since.
        if (_programs.AnyIsOpen)
        {
            Status = "One of them is still open. Close it first.";
            return;
        }
        IsRunning = true;
        Status = $"Close {name} to choose again.";
        try
        {
            await _programs.RunAsync(program);
            Status = Choose;
        }
        catch (MailFileException error)
        {
            Status = error.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }
}

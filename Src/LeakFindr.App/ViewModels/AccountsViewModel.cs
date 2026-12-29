using CommunityToolkit.Mvvm.ComponentModel;
using LeakFindr.Core.Services;

namespace LeakFindr.App.ViewModels;

/// <summary>Every account on file.</summary>
internal sealed partial class AccountsViewModel(AppServices services) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<AccountView> Accounts { get; private set; } = [];

    public bool IsEmpty => Accounts.Count == 0;

    public void Load() => Accounts = services.Accounts.List();
}

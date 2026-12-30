using CommunityToolkit.Mvvm.ComponentModel;

namespace LeakFindr.Mail.App;

/// <summary>The box above a list that says how it is sorted.</summary>
/// <param name="list">Names the list in the settings.</param>
/// <param name="chosen">For when another way was chosen in the box.</param>
internal sealed class SortChoice(string list, IReadOnlyList<string> names, Action chosen) : ObservableObject
{
    public string List => list;

    public IReadOnlyList<string> Names => names;

    public int Index { get; private set; }

    public string? Chosen
    {
        get => names[Index];
        set
        {
            // A box that leaves the screen can report that nothing is chosen.
            if (value is null || !Set(value))
                return;
            chosen();
        }
    }

    /// <summary>What was chosen last time. A name that is not known, such as from another version, is left out.</summary>
    public void Restore(string? name) => Set(name ?? "");

    private bool Set(string name)
    {
        int index = names.ToList().IndexOf(name);
        if (index < 0 || index == Index)
            return false;
        Index = index;
        OnPropertyChanged(nameof(Chosen));
        return true;
    }
}

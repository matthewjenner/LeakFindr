using CommunityToolkit.Mvvm.ComponentModel;

namespace LeakFindr.Mail.App;

/// <summary>A box above a list that says how it is sorted, or what is in it.</summary>
/// <param name="label">What stands before the box.</param>
/// <param name="list">Names the choice in the settings.</param>
/// <param name="chosen">For when something else was chosen in the box.</param>
/// <param name="usual">What is chosen at first.</param>
internal sealed class SortChoice(string label, string list, IReadOnlyList<string> names, Action chosen, int usual = 0) : ObservableObject
{
    public string Label => label;

    public string List => list;

    public IReadOnlyList<string> Names => names;

    public int Index { get; private set; } = usual;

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

using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace LeakFindr.Launcher;

internal interface IFolderPicker
{
    /// <summary>The chosen folder, or null.</summary>
    Task<string?> PickAsync();
}

/// <summary>The system's folder dialog. Only the path comes out.</summary>
internal sealed class FolderPicker(TopLevel window) : IFolderPicker
{
    public async Task<string?> PickAsync()
    {
        IReadOnlyList<IStorageFolder> chosen = await window.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Choose the folder with your saved messages" });
        return chosen.Count == 0 ? null : chosen[0].TryGetLocalPath();
    }
}

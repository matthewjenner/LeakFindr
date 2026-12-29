using Avalonia.Controls;
using Avalonia.Platform.Storage;
using LeakFindr.App.ViewModels;

namespace LeakFindr.App.Views;

/// <summary>The system's file dialogs. Only paths come out: Platform reads and writes the files, with its own checks.</summary>
internal sealed class FilePicker(TopLevel window) : IFilePicker
{
    private static readonly FilePickerFileType Csv = new("CSV file") { Patterns = ["*.csv"] };

    public async Task<string?> PickStatementAsync()
    {
        IReadOnlyList<IStorageFile> chosen = await window.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = "Choose the exported card statement", FileTypeFilter = [Csv] });
        return chosen.Count == 0 ? null : chosen[0].TryGetLocalPath();
    }

    public async Task<string?> PickExportAsync()
    {
        // Platform never replaces a file, so offering to would be a false promise.
        IStorageFile? chosen = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export transactions, not encrypted",
            SuggestedFileName = "leakfindr-export",
            DefaultExtension = "csv",
            FileTypeChoices = [Csv],
            ShowOverwritePrompt = false,
        });
        return chosen?.TryGetLocalPath();
    }
}

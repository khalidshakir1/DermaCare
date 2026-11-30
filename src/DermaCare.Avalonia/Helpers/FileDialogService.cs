using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace DermaCare.Avalonia.Helpers;

public interface IFileDialogService
{
    Task<string?> OpenFileAsync(string title, string filterName, params string[] extensions);
    Task<string?> SaveFileAsync(string title, string defaultFileName, string defaultExtension, string filterName, params string[] extensions);
}

public class FileDialogService : IFileDialogService
{
    public async Task<string?> OpenFileAsync(string title, string filterName, params string[] extensions)
    {
        var topLevel = GetTopLevel();
        if (topLevel is null) return null;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new(filterName) { Patterns = extensions.Select(e => e.StartsWith("*.") ? e : $"*.{e.TrimStart('.')}").ToArray() }
            }
        });

        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> SaveFileAsync(string title, string defaultFileName, string defaultExtension, string filterName, params string[] extensions)
    {
        var topLevel = GetTopLevel();
        if (topLevel is null) return null;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = defaultFileName,
            DefaultExtension = defaultExtension,
            FileTypeChoices = new List<FilePickerFileType>
            {
                new(filterName) { Patterns = extensions.Select(e => e.StartsWith("*.") ? e : $"*.{e.TrimStart('.')}").ToArray() }
            }
        });

        return file?.TryGetLocalPath();
    }

    private static TopLevel? GetTopLevel()
    {
        var mainWindow = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        return mainWindow is not null ? TopLevel.GetTopLevel(mainWindow) : null;
    }
}

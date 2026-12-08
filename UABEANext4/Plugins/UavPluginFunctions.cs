using Avalonia.Platform.Storage;
using System;
using System.Threading.Tasks;
using UABEANext4.Interfaces;
using UABEANext4.Logic.Dialogs;
using UABEANext4.Util;
using UABEANext4.ViewModels.Dialogs;

namespace UABEANext4.Plugins;

public class UavPluginFunctions : IUavPluginFunctions
{
    private readonly IDialogService _dialogService;
    private readonly IStorageProvider _storageProvider;

    public UavPluginFunctions(IDialogService dialogService)
    {
        _dialogService = dialogService;

        var storageProvider = StorageService.GetStorageProvider() ??
            throw new InvalidOperationException("The requested service type was not registered.");

        _storageProvider = storageProvider;
    }

    public async Task<string[]> ShowOpenFileDialog(FilePickerOpenOptions options)
    {
        var result = await _storageProvider.OpenFilePickerAsync(options);
        return FileDialogUtils.GetOpenFileDialogFiles(result);
    }

    public async Task<string?> ShowSaveFileDialog(FilePickerSaveOptions options)
    {
        var result = await _storageProvider.SaveFilePickerAsync(options);
        return FileDialogUtils.GetSaveFileDialogFile(result);
    }

    public async Task<string?> ShowOpenFolderDialog(FolderPickerOpenOptions options)
    {
        var result = await _storageProvider.OpenFolderPickerAsync(options);
        var folders = FileDialogUtils.GetOpenFolderDialogFolders(result);
        if (folders.Length != 1)
            return null;

        return folders[0];
    }

    public async Task<T?> ShowDialog<T>(IDialogAware<T> dialogAware)
    {
        return await _dialogService.ShowDialog(dialogAware);
    }

    public async Task ShowMessageDialog(string title, string message)
    {
        await _dialogService.ShowMessageBox(title, message, MessageBoxType.OK);
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace UABEANext4.Util;

internal static class StorageService
{
    public static IStorageProvider? GetStorageProvider()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            return window.StorageProvider;
        }

        if (Application.Current?.ApplicationLifetime is ISingleViewApplicationLifetime { MainView: { } mainView })
        {
            var presentationSrc = mainView.GetPresentationSource();
            if (presentationSrc is { RootVisual: TopLevel topLevel })
            {
                return topLevel.StorageProvider;
            }
        }

        return null;
    }
}

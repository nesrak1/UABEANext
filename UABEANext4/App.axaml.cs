using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using UABEANext4.Logic.Configuration;
using UABEANext4.Logic.Dialogs;
using UABEANext4.Logic.Progress;
using UABEANext4.Logic.Schedulers;
using UABEANext4.Plugins;
using UABEANext4.Views;

namespace UABEANext4;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Line below is needed to remove Avalonia data validation.
        // Without this line you will get duplicate validations from both Avalonia and CT
        //BindingPlugins.DataValidators.RemoveAt(0);

        Window? mainWindow = null;
        Control? mainControl = null;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            mainWindow = desktop.MainWindow = new MainWindow();
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            mainControl = singleViewPlatform.MainView = new MainView();
        }

        var vmFac = BuildVmFactory(mainWindow);

        if (mainWindow is not null)
            mainWindow.DataContext = vmFac.Main();
        else if (mainControl is not null)
            mainControl.DataContext = vmFac.Main();

        base.OnFrameworkInitializationCompleted();
    }

    private ViewModelFactory BuildVmFactory(Window? mainWindow)
    {
        var viewLocator = new ViewLocator();

        IDialogService dialogSvc = mainWindow is not null
            ? new DialogService(mainWindow, viewLocator)
            : new DummyDialogService();

        var pluginFuncs = new UavPluginFunctions(dialogSvc);

        var progressSvc = new ProgressService();

        var configSvc = new ConfigurationService();

        var bgScheduler = new AvaloniaDispatcherScheduler(DispatcherPriority.Background);

        return new ViewModelFactory(dialogSvc, pluginFuncs, progressSvc, configSvc, bgScheduler);
    }
}

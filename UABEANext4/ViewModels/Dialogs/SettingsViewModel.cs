using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Reflection;
using UABEANext4.Interfaces;
using UABEANext4.Logic.Configuration;

namespace UABEANext4.ViewModels.Dialogs;

public partial class SettingsViewModel : ViewModelBase, IDialogAware
{
    [ObservableProperty]
    private ObservableCollection<ConfigurationItemBase> _configItems = [];

    public string Title => "Settings";
    public int Width => 350;
    public int Height => 550;
    public bool IsModal => true;

    public SettingsViewModel(ConfigurationService configSvc)
    {
        var properties = typeof(ConfigurationValues)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        var configSettings = configSvc.Settings;
        foreach (var property in properties)
        {
            var propType = property.PropertyType;
            if (propType == typeof(bool))
            {
                ConfigItems.Add(new ConfigurationBooleanItem(property, configSettings));
            }
            else if (propType == typeof(int))
            {
                ConfigItems.Add(new ConfigurationIntegerItem(property, configSettings));
            }
            else if (propType.IsEnum)
            {
                ConfigItems.Add(new ConfigurationEnumItem(property, configSettings));
            }
        }
    }
}

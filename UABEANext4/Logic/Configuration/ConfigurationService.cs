using Avalonia;
using Avalonia.Styling;
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using UABEANext4.Util;

namespace UABEANext4.Logic.Configuration;

public class ConfigurationService
{
    public const string CONFIG_FILENAME = "config.json";
    public ConfigurationValues Settings { get; }

    private readonly Action<ConfigurationService> _saveDebounceFunc = DebounceUtils.Debounce(
        (ConfigurationService configSvc) => configSvc.SaveConfig(), 500);

    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public ConfigurationService()
    {
        var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, CONFIG_FILENAME);
        if (!File.Exists(configPath))
        {
            Settings = new ConfigurationValues();
        }
        else
        {
            var configText = File.ReadAllText(configPath);
            try
            {
                Settings = JsonSerializer.Deserialize<ConfigurationValues>(configText, OPTIONS)
                    ?? new ConfigurationValues();
            }
            catch
            {
                Settings = new ConfigurationValues();
            }
        }

        Settings.PropertyChanged += (_, e) =>
        {
            // special case: theme updates immediately
            if (e.PropertyName == nameof(Settings.ThemeType) && Application.Current is not null)
            {
                Application.Current.RequestedThemeVariant = Settings.ThemeType switch
                {
                    ConfigurationThemeType.Auto => ThemeVariant.Default,
                    ConfigurationThemeType.Light => ThemeVariant.Light,
                    ConfigurationThemeType.Dark => ThemeVariant.Dark,
                    _ => ThemeVariant.Default // shouldn't happen
                };
            }

            _saveDebounceFunc(this);
        };
    }

    public void SaveConfig()
    {
        var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, CONFIG_FILENAME);
        var configText = JsonSerializer.Serialize(Settings, OPTIONS);
        File.WriteAllText(configPath, configText);
    }
}
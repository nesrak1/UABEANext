using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace UABEANext4.Logic.Configuration;

public partial class ConfigurationValues : ObservableObject
{
    [ObservableProperty]
    [property: ConfigTitle("Theme Type")]
    [property: ConfigDesc("The theme to use.")]
    private ConfigurationThemeType _themeType = ConfigurationThemeType.Auto;

    [ObservableProperty]
    [property: ConfigTitle("Use Managed over IL2CPP")]
    [property: ConfigDesc("Use the Managed folder if it exists, rather than use CPP2IL.")]
    private bool _useManagedOverIl2cpp = false;

    [ObservableProperty]
    [property: ConfigTitle("Listing Filename Length Limit")]
    [property: ConfigDesc("Maximum length for the asset name when generating asset list.")]
    [property: ConfigRange(0, int.MaxValue)]
    private int _listingNameLength = 300;

    [ObservableProperty]
    [property: ConfigTitle("Save with compression")]
    [property: ConfigDesc("Bundles will compress with the original compression type on any save.")]
    private bool _compressBundlesOnSave = false;

    [ObservableProperty]
    [property: ConfigTitle("Export Filename Length Limit")]
    [property: ConfigDesc("Maximum length for the asset name when exporting assets.")]
    [property: ConfigRange(0, int.MaxValue)]
    private int _exportNameLength = 150;

    [ObservableProperty]
    [property: ConfigTitle("Export/Import Plain Filenames")]
    [property: ConfigDesc("Export as a name only, instead of a name + source file + path ID.\nTwo assets with the same name will cause issues, use at your own risk!")]
    private bool _exportImportJustNames = false;

    [ObservableProperty]
    [property: ConfigTitle("Load Container Paths")]
    [property: ConfigDesc("Load container paths, which may take a while when loading many assets.")]
    private bool _loadContainerPaths = true;

    [ObservableProperty]
    [property: ConfigTitle("Full Crop Sprites")]
    [property: ConfigDesc("When unchecked, sprites are placed on a virtual canvas with padding. When checked, sprites are fully cropped.")]
    private bool _fullCropSprites = true;
}

[AttributeUsage(AttributeTargets.Property)]
public class ConfigTitle(string title) : Attribute
{
    public string Title { get; } = title;
}

[AttributeUsage(AttributeTargets.Property)]
public class ConfigDesc(string description) : Attribute
{
    public string Description { get; } = description;
}

[AttributeUsage(AttributeTargets.Property)]
public class ConfigRange(int min, int max) : Attribute
{
    public int Minimum { get; } = min;
    public int Maximum { get; } = max;
}

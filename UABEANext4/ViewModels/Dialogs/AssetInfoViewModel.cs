using AssetsTools.NET.Extra;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Linq;
using UABEANext4.AssetWorkspace;
using UABEANext4.Interfaces;
using UABEANext4.Logic.AssetInfo;
using UABEANext4.Logic.Configuration;
using UABEANext4.Logic.Dialogs;

namespace UABEANext4.ViewModels.Dialogs;

public partial class AssetInfoViewModel : ViewModelBase, IDialogAware
{
    public List<WorkspaceItem> Items { get; }

    private WorkspaceItem? _selectedItem;
    public WorkspaceItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            _selectedItem = value;

            if (_selectedItem is not { Object: AssetsFileInstance inst })
            {
                GeneralInfo = null;
                TypeTreeInfo = null;
                ExternalsInfo = null;
                ScriptsInfo = null;
                return;
            }

            GeneralInfo = new GeneralInfo(inst);
            TypeTreeInfo = new TypeTreeInfo(_workspace, inst);
            ExternalsInfo = new ExternalInfo(_workspace, inst, _vmFac, _dialogSvc);
            ScriptsInfo = new ScriptInfo(_workspace, inst);
        }
    }

    [ObservableProperty]
    private GeneralInfo? _generalInfo;
    [ObservableProperty]
    private TypeTreeInfo? _typeTreeInfo;
    [ObservableProperty]
    private ExternalInfo? _externalsInfo;
    [ObservableProperty]
    private ScriptInfo? _scriptsInfo;

    private readonly Workspace _workspace;

    private readonly ViewModelFactory _vmFac;
    private readonly IDialogService _dialogSvc;

    public string Title => "Asset Info";
    public int Width => 650;
    public int Height => 500;

    public bool IsModal => false;

    [Obsolete("This constructor is for the designer only and should not be used directly.", true)]
    public AssetInfoViewModel()
    {
        _vmFac = null!;
        _dialogSvc = null!;

        Items = [];

        _workspace = new Workspace(new DummyDialogService(), new ConfigurationValues());
    }

    public AssetInfoViewModel(Workspace workspace, IEnumerable<WorkspaceItem> items,
        ViewModelFactory vmFac, IDialogService dialogSvc)
    {
        _vmFac = vmFac;
        _dialogSvc = dialogSvc;

        Items = items.ToList();
        _workspace = workspace;
    }
}

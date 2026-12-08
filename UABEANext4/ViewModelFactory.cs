using AssetsTools.NET;
using AssetsTools.NET.Extra;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reactive.Concurrency;
using System.Windows.Input;
using UABEANext4.AssetWorkspace;
using UABEANext4.Logic.Configuration;
using UABEANext4.Logic.Dialogs;
using UABEANext4.Logic.Progress;
using UABEANext4.Plugins;
using UABEANext4.ViewModels;
using UABEANext4.ViewModels.Dialogs;
using UABEANext4.ViewModels.Documents;
using UABEANext4.ViewModels.Menu;
using UABEANext4.ViewModels.Tools;

namespace UABEANext4;

// todo: (maybe?) for extra fun, write a source generator that does
// this automatically and handles when the constructors might change.

[SuppressMessage("Performance", "CA1822:Mark members as static",
    Justification = "Consistency + potential future services might be added.")]
[SuppressMessage("Style", "IDE0090:Use 'new(...)'",
    Justification = "Repeating the class name makes the params line up closer.")]
public class ViewModelFactory
{
    private readonly IDialogService _dialogSvc;
    private readonly IUavPluginFunctions _pluginFuncs;
    private readonly ProgressService _progressSvc;
    private readonly ConfigurationService _configSvc;
    private readonly IScheduler? _bgScheduler;

    public ViewModelFactory(
        IDialogService dialogSvc,
        IUavPluginFunctions pluginFuncs,
        ProgressService progressSvc,
        ConfigurationService configSvc,
        IScheduler? bgScheduler)
    {
        _dialogSvc = dialogSvc;
        _pluginFuncs = pluginFuncs;
        _progressSvc = progressSvc;
        _configSvc = configSvc;
        _bgScheduler = bgScheduler;
    }

    #region Main
    public MainViewModel Main() =>
        new MainViewModel(this, _dialogSvc, _configSvc, _progressSvc, _bgScheduler);
    #endregion

    #region Dialogs
    public AddAssetViewModel AddAsset(Workspace workspace, List<AssetsFileInstance> fileInsts) =>
        new AddAssetViewModel(workspace, fileInsts, _dialogSvc);

    public AddExternalViewModel AddExternal(AssetsFileExternal? external) =>
        new AddExternalViewModel(external, _dialogSvc);

    public AssetDataSearchViewModel AssetDataSearch(Workspace workspace, List<AssetsFileInstance> items) =>
        new AssetDataSearchViewModel(workspace, items, _dialogSvc);

    public AssetInfoViewModel AssetInfo(Workspace workspace, IEnumerable<WorkspaceItem> items) =>
        new AssetInfoViewModel(workspace, items, this, _dialogSvc);

    // todo
    //public AssetReferencesViewModel AssetReferences(Workspace workspace, AssetInst target) =>
    //    new AssetReferencesViewModel(workspace, target, _dialogSvc);

    public BatchImportViewModel BatchImport(Workspace workspace, List<AssetInst> selection, string directory, List<string> extensions) =>
        new BatchImportViewModel(workspace, selection, directory, extensions);

    public EditDataViewModel EditData(AssetTypeValueField baseField, RefTypeManager refMan) =>
        new EditDataViewModel(baseField, refMan, _dialogSvc);

    public MessageBoxViewModel MessageBox(string title, string text, MessageBoxType type) =>
        new MessageBoxViewModel(title, text, type);

    public MessageBoxViewModel MessageBox(string title, string text, MessageBoxType type, List<string> buttonTexts) =>
        new MessageBoxViewModel(title, text, type, buttonTexts);

    public RenameFileViewModel RenameFile(string originalName) =>
        new RenameFileViewModel(originalName);

    public SelectDumpViewModel SelectDump(bool hideAnyOption) =>
        new SelectDumpViewModel(hideAnyOption);

    public SelectTypeFilterViewModel SelectTypeFilter(List<TypeFilterTypeEntry> filterTypes) =>
        new SelectTypeFilterViewModel(filterTypes);

    public SettingsViewModel Settings() =>
        new SettingsViewModel(_configSvc);

    public VersionSelectViewModel VersionSelect() =>
        new VersionSelectViewModel();
    #endregion

    #region Documents
    public AssetDocumentViewModel AssetDocument(Workspace workspace, bool loadContainers) =>
        new AssetDocumentViewModel(workspace, loadContainers, this, _dialogSvc, _pluginFuncs);

    public BlankDocumentViewModel BlankDocument() =>
        new BlankDocumentViewModel();
    #endregion

    #region Menus
    public MenuOptionViewModel MenuOption(string header, ICommand? command = null, object? parameter = null, string? iconPath = null) =>
        new MenuOptionViewModel(header, command, parameter, iconPath);
    #endregion

    #region Tools
    public HierarchyToolViewModel HierarchyTool(Workspace workspace) =>
        new HierarchyToolViewModel(workspace);

    public ImagePreviewViewModel ImagePreview() =>
        new ImagePreviewViewModel();

    public InspectorToolViewModel InspectorTool(Workspace workspace) =>
        new InspectorToolViewModel(workspace);

    public PreviewerToolViewModel PreviewerTool(Workspace workspace) =>
        new PreviewerToolViewModel(workspace, _dialogSvc, _pluginFuncs);

    public WorkspaceExplorerToolViewModel WorkspaceExplorerTool(Workspace workspace) =>
        new WorkspaceExplorerToolViewModel(workspace, _dialogSvc);
    #endregion
}
